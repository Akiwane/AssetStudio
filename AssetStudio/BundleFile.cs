using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using AssetStudio.CustomOptions;
using K4os.Compression.LZ4;

namespace AssetStudio
{
    [Flags]
    public enum ArchiveFlags
    {
        CompressionTypeMask = 0x3f,
        BlocksAndDirectoryInfoCombined = 0x40,
        BlocksInfoAtTheEnd = 0x80,
        OldWebPluginCompatibility = 0x100,
        BlockInfoNeedPaddingAtStart = 0x200
    }

    [Flags]
    public enum CnEncryptionFlags
    {
        V1 = 0x200,
        V2_V3 = 0x1400,
    }

    [Flags]
    public enum StorageBlockFlags
    {
        CompressionTypeMask = 0x3f,
        Streamed = 0x40
    }

    public enum CompressionType
    {
        Auto = -1,
        None,
        Lzma,
        Lz4,
        Lz4HC,
        Lzham,
        Zstd, //custom
        Oodle, //custom
    }

    public class BundleFile
    {
        public readonly bool IsDataAfterBundle;
        private readonly CustomBundleOptions _bundleOptions;

        public class Header
        {
            public string signature;
            public uint version;
            public string unityVersion;
            public UnityVersion unityRevision;
            public long size;
            public uint compressedBlocksInfoSize;
            public uint uncompressedBlocksInfoSize;
            public ArchiveFlags flags;
        }

        public class StorageBlock
        {
            public uint compressedSize;
            public uint uncompressedSize;
            public StorageBlockFlags flags;
        }

        public class Node
        {
            public long offset;
            public long size;
            public uint flags;
            public string path;
        }

        public Header m_Header;
        private StorageBlock[] m_BlocksInfo;
        private Node[] m_DirectoryInfo;

        public List<StreamFile> fileList;
        public Node[] DirectoryInfo => m_DirectoryInfo;

        public BundleFile(FileReader reader, CustomBundleOptions bundleOptions, bool isMultiBundle = false)
        {
            _bundleOptions = bundleOptions;
            m_Header = new Header();
            m_Header.signature = reader.ReadStringToNull();
            m_Header.version = reader.ReadUInt32();
            m_Header.unityVersion = reader.ReadStringToNull();
            m_Header.unityRevision = UnityVersion.TryParse(reader.ReadStringToNull(), out var ver) ? ver : new UnityVersion();
            
            switch (m_Header.signature)
            {
                case "UnityArchive":
                    break; //TODO
                case "UnityWeb":
                case "UnityRaw":
                    if (m_Header.version == 6)
                    {
                        goto case "UnityFS";
                    }
                    ReadHeaderAndBlocksInfo(reader);
                    using (reader)
                    {
                        ReadFiles(ReadBlocksAndDirectory(reader));
                    }
                    break;
                case "UnityFS":
                    ReadHeader(reader);

                    var bundleSize = m_Header.size;
                    var streamSize = reader.BaseStream.Length;
                    if (bundleSize > streamSize)
                        Logger.Warning("Bundle size is incorrect.");
                    IsDataAfterBundle = streamSize - bundleSize > 200;
                    
                    var unityVer = m_Header.unityRevision;
                    var customUnityVer = _bundleOptions.Options.CustomUnityVersion;
                    if (customUnityVer != null)
                    {
                        if (!unityVer.IsStripped && customUnityVer != unityVer)
                        {
                            Logger.Warning($"Detected Unity version is different from the specified one ({customUnityVer.FullVersion.Color(ColorConsole.BrightCyan)}).\n" +
                                $"Assets may load with errors.\n" +
                                $"It is recommended to specify the detected Unity version: {unityVer.FullVersion.Color(ColorConsole.BrightCyan)}");
                        }
                        unityVer = customUnityVer;
                    }
                    UnityCnCheck(reader, unityVer);
                    
                    ReadBlocksInfoAndDirectory(reader, unityVer);

                    if (IsUncompressedBundle && !IsDataAfterBundle && !isMultiBundle)
                    {
                        Logger.Debug($"[Uncompressed bundle] BlockData count: {m_BlocksInfo.Length}");
                        ReadFiles(reader.BaseStream, reader.Position);
                        break;
                    }
                    
                    ReadFiles(ReadBlocks(reader));
                    if (!IsDataAfterBundle)
                        reader.Close();

                    break;
            }
        }

        private void ReadHeaderAndBlocksInfo(FileReader reader)
        {
            if (m_Header.version >= 4)
            {
                var hash = reader.ReadBytes(16);
                var crc = reader.ReadUInt32();
            }
            var minimumStreamedBytes = reader.ReadUInt32();
            m_Header.size = reader.ReadUInt32();
            var numberOfLevelsToDownloadBeforeStreaming = reader.ReadUInt32();
            var levelCount = reader.ReadInt32();
            m_BlocksInfo = new StorageBlock[1];
            for (int i = 0; i < levelCount; i++)
            {
                var storageBlock = new StorageBlock
                {
                    compressedSize = reader.ReadUInt32(),
                    uncompressedSize = reader.ReadUInt32(),
                };
                if (i == levelCount - 1)
                {
                    m_BlocksInfo[0] = storageBlock;
                }
            }
            if (m_Header.version >= 2)
            {
                var completeFileSize = reader.ReadUInt32();
            }
            if (m_Header.version >= 3)
            {
                var fileInfoHeaderSize = reader.ReadUInt32();
            }
            reader.Position = m_Header.size;
        }

        private Stream CreateBlocksStream(string path)
        {
            var uncompressedSizeSum = m_BlocksInfo.Sum(x => x.uncompressedSize);
            if (uncompressedSizeSum < int.MaxValue && !_bundleOptions.DecompressToDisk) 
                return new MemoryStream((int)uncompressedSizeSum);

            if (!Directory.Exists(Path.GetDirectoryName(path)))
            {
                var tempDir = Path.Combine(Directory.GetCurrentDirectory(), "Studio_temp");
                Directory.CreateDirectory(tempDir);
                var filename = Path.GetFileName(path);
                var hash = path.GetHashCode();
                path = Path.Combine(tempDir, $"{filename}_{hash:X}");
            }
            return new TempFileStream(path + ".temp", FileMode.Create);
        }

        private Stream ReadBlocksAndDirectory(FileReader reader)
        {
            var blocksStream = CreateBlocksStream(reader.FullPath);
            var isCompressed = m_Header.signature == "UnityWeb";
            foreach (var blockInfo in m_BlocksInfo)
            {
                var uncompressedBytes = reader.ReadBytes((int)blockInfo.compressedSize);
                if (isCompressed)
                {
                    using (var memoryStream = new MemoryStream(uncompressedBytes))
                    {
                        using (var decompressStream = BundleDecompressionHelper.DecompressLzmaStream(memoryStream))
                        {
                            uncompressedBytes = decompressStream.ToArray();
                        }
                    }
                }
                blocksStream.Write(uncompressedBytes, 0, uncompressedBytes.Length);
            }
            blocksStream.Position = 0;

            var blocksReader = new EndianBinaryReader(blocksStream);
            var nodesCount = blocksReader.ReadInt32();
            m_DirectoryInfo = new Node[nodesCount];
            for (var i = 0; i < nodesCount; i++)
            {
                m_DirectoryInfo[i] = new Node
                {
                    path = blocksReader.ReadStringToNull(),
                    offset = blocksReader.ReadUInt32(),
                    size = blocksReader.ReadUInt32()
                };
            }

            return blocksStream;
        }

        private void ReadFiles(Stream inputStream, long blocksOffset = 0)
        {
            fileList = new List<StreamFile>(m_DirectoryInfo.Length);
            foreach (var node in m_DirectoryInfo)
            {
                var file = new StreamFile();
                fileList.Add(file);
                file.path = node.path;
                file.fileName = Path.GetFileName(node.path);
                try
                {
                    file.stream = new OffsetStream(inputStream, node.offset + blocksOffset, node.size);
                }
                catch (IOException e)
                {
                    Logger.Warning($"Failed to access {file.fileName} file.\n{e}");
                }
            }
        }

        private void ReadHeader(FileReader reader)
        {
            m_Header.size = reader.ReadInt64();
            m_Header.compressedBlocksInfoSize = reader.ReadUInt32();
            m_Header.uncompressedBlocksInfoSize = reader.ReadUInt32();
            m_Header.flags = (ArchiveFlags)reader.ReadUInt32();
            if (m_Header.signature != "UnityFS")
            {
                reader.ReadByte();
            }
        }

        private void ReadBlocksInfoAndDirectory(FileReader reader, UnityVersion unityVer, bool silent = false)
        {
            byte[] blocksInfoBytes;

            if (m_Header.version >= 7)
            {
                reader.AlignStream(16);
            }
            else if (unityVer >= (2019, 4) && m_Header.flags != ArchiveFlags.BlocksAndDirectoryInfoCombined)
            {
                //check if we need to align the reader
                //- align to 16 bytes and check if all are 0
                //- if not, reset the reader to the previous position
                var preAlign = reader.Position;
                var alignData = reader.ReadBytes((16 - (int)(preAlign % 16)) % 16);
                if (alignData.Any(x => x != 0))
                {
                    reader.Position = preAlign;
                }
            }

            var compressedSize = (int)m_Header.compressedBlocksInfoSize;
            var uncompressedSize = (int)m_Header.uncompressedBlocksInfoSize;
            if (uncompressedSize < 0 || compressedSize < 0 || compressedSize > reader.BaseStream.Length)
            {
                throw new IOException("Incorrect blockInfo length.\nBlockInfo sizes might be encrypted.\n");
            }

            if ((m_Header.flags & ArchiveFlags.BlocksInfoAtTheEnd) != 0)
            {
                var position = reader.Position;
                reader.Position = m_Header.size - compressedSize;
                blocksInfoBytes = reader.ReadBytes(compressedSize);
                reader.Position = position;
            }
            else //0x40 BlocksAndDirectoryInfoCombined
            {
                blocksInfoBytes = reader.ReadBytes(compressedSize);
            }
            
            var customBlockInfoCompression = _bundleOptions.CustomBlockInfoCompression;
            var compressionType = (CompressionType)(m_Header.flags & ArchiveFlags.CompressionTypeMask);
            if (customBlockInfoCompression == CompressionType.Auto)
            {
                if (!silent && compressionType > CompressionType.Lzham && Enum.IsDefined(typeof(CompressionType), compressionType))
                {
                    Logger.Warning($"Non-standard blockInfo compression type: {(int)compressionType}. Trying to decompress as {compressionType} archive..");
                }
            }
            else if (compressionType != CompressionType.None)
            {
                compressionType = customBlockInfoCompression;
                if (!silent)
                {
                    Logger.Info($"Custom blockInfo compression type: {customBlockInfoCompression}");
                }
            }
            Logger.Debug($"BlockInfo compression: {compressionType}");

            int numWrite;
            var errorMsg = string.Empty;
            MemoryStream blocksInfoUncompressedStream;
            switch (compressionType)
            {
                case CompressionType.None:
                {
                    blocksInfoUncompressedStream = new MemoryStream(blocksInfoBytes);
                    numWrite = compressedSize;
                    break;
                }
                case CompressionType.Lzma:
                {
                    blocksInfoUncompressedStream = new MemoryStream(uncompressedSize);
                    using (var blocksInfoCompressedStream = new MemoryStream(blocksInfoBytes))
                    {
                        numWrite = (int)BundleDecompressionHelper.DecompressLzmaStream(blocksInfoCompressedStream, blocksInfoUncompressedStream, compressedSize, uncompressedSize, ref errorMsg);
                    }
                    blocksInfoUncompressedStream.Position = 0;
                    break;
                }
                case CompressionType.Lz4:
                case CompressionType.Lz4HC:
                case CompressionType.Zstd:
                case CompressionType.Oodle:
                {
                    var uncompressedBytes = new byte[uncompressedSize];
                    numWrite = BundleDecompressionHelper.DecompressBlock(compressionType, blocksInfoBytes, uncompressedBytes, ref errorMsg);
                    blocksInfoUncompressedStream = new MemoryStream(uncompressedBytes);
                    break;
                }
                case CompressionType.Lzham:
                    throw new IOException($"Unsupported blockInfo compression type: {compressionType}.\n");
                default:
                    throw new IOException($"Unknown blockInfo compression type: {compressionType}.\nYou may try to specify the compression type manually.\n");
            }

            if (numWrite != uncompressedSize)
            {
                var msg = $"{compressionType} blockInfo decompression error. {errorMsg}\nWrite {numWrite} bytes but expected {uncompressedSize} bytes.";
                var exMsg = compressionType > CompressionType.Lz4HC || customBlockInfoCompression != CompressionType.Auto
                    ? "Wrong compression type or blockInfo data might be encrypted."
                    : "BlockInfo data might be encrypted.";
                throw new IOException($"{msg}\n{exMsg}\n");
            }

            using (var blocksInfoReader = new EndianBinaryReader(blocksInfoUncompressedStream))
            {
                var uncompressedDataHash = blocksInfoReader.ReadBytes(16);
                var blocksInfoCount = blocksInfoReader.ReadInt32();
                m_BlocksInfo = new StorageBlock[blocksInfoCount];
                for (var i = 0; i < blocksInfoCount; i++)
                {
                    m_BlocksInfo[i] = new StorageBlock
                    {
                        uncompressedSize = blocksInfoReader.ReadUInt32(),
                        compressedSize = blocksInfoReader.ReadUInt32(),
                        flags = (StorageBlockFlags)blocksInfoReader.ReadUInt16()
                    };
                }

                var nodesCount = blocksInfoReader.ReadInt32();
                m_DirectoryInfo = new Node[nodesCount];
                for (var i = 0; i < nodesCount; i++)
                {
                    m_DirectoryInfo[i] = new Node
                    {
                        offset = blocksInfoReader.ReadInt64(),
                        size = blocksInfoReader.ReadInt64(),
                        flags = blocksInfoReader.ReadUInt32(),
                        path = blocksInfoReader.ReadStringToNull(),
                    };
                }
            }
            if ((m_Header.flags & ArchiveFlags.BlockInfoNeedPaddingAtStart) != 0)
            {
                reader.AlignStream(16);
            }
        }

        private Stream ReadBlocks(FileReader reader)
        {
            var customBlockCompression = _bundleOptions.CustomBlockCompression;
            var blocksStream = CreateBlocksStream(reader.FullPath);
            var blocksCompression = m_BlocksInfo.Max(x => (CompressionType)(x.flags & StorageBlockFlags.CompressionTypeMask));
            var blockSize = (int)m_BlocksInfo.Max(x => x.uncompressedSize);
            Logger.Debug($"BlockData compression: {blocksCompression}\n" +
                         $"BlockData count: {m_BlocksInfo.Length}\n" +
                         $"BlockSize: {blockSize}");

            if (customBlockCompression == CompressionType.Auto)
            {
                if (blocksCompression > CompressionType.Lzham && Enum.IsDefined(typeof(CompressionType), blocksCompression))
                {
                    Logger.Warning($"Non-standard block compression type: {(int)blocksCompression}. Trying to decompress as {blocksCompression} archive..");
                }
            }
            else
            {
                Logger.Info($"Custom block compression type: {customBlockCompression}");
                blocksCompression = customBlockCompression;
            }

            byte[] sharedCompressedBuff = null;
            byte[] sharedUncompressedBuff = null;
            if (blocksCompression > CompressionType.Lzma && blocksCompression != CompressionType.Lzham)
            {
                sharedCompressedBuff = BigArrayPool<byte>.Shared.Rent(blockSize);
                sharedUncompressedBuff = BigArrayPool<byte>.Shared.Rent(blockSize);
            }

            try
            {
                for (var i = 0; i < m_BlocksInfo.Length; i++)
                {
                    var blockInfo = m_BlocksInfo[i];
                    var compressionType = (CompressionType)(blockInfo.flags & StorageBlockFlags.CompressionTypeMask);

                    if (customBlockCompression != CompressionType.Auto && compressionType > 0)
                    {
                        compressionType = customBlockCompression;
                    }
                    var debugMsg = $"[{i:D2}] Compression: {compressionType} | UncompressedSize: {blockInfo.uncompressedSize} | CompressedSize: {blockInfo.compressedSize} ";

                    long numWrite;
                    var errorMsg = string.Empty;
                    switch (compressionType)
                    {
                        case CompressionType.None:
                            reader.BaseStream.CopyTo(blocksStream, blockInfo.compressedSize);
                            numWrite = blockInfo.compressedSize;
                            break;
                        case CompressionType.Lzma:
                            numWrite = BundleDecompressionHelper.DecompressLzmaStream(reader.BaseStream, blocksStream, blockInfo.compressedSize, blockInfo.uncompressedSize, ref errorMsg);
                            break;
                        case CompressionType.Lz4:
                        case CompressionType.Lz4HC:
                        case CompressionType.Zstd:
                        case CompressionType.Oodle:
                            var compressedSize = (int)blockInfo.compressedSize;
                            var uncompressedSize = (int)blockInfo.uncompressedSize;

                            sharedCompressedBuff.AsSpan().Clear();
                            sharedUncompressedBuff.AsSpan().Clear();

                            var read = reader.Read(sharedCompressedBuff, 0, compressedSize);
                            debugMsg += $"(read: {read.ToString().ColorIf(read != compressedSize, ColorConsole.BrightRed)})";
                            var compressedSpan = new ReadOnlySpan<byte>(sharedCompressedBuff, 0, compressedSize);
                            var uncompressedSpan = new Span<byte>(sharedUncompressedBuff, 0, uncompressedSize);

                            numWrite = BundleDecompressionHelper.DecompressBlock(compressionType, compressedSpan, uncompressedSpan, ref errorMsg);
                            if (numWrite == uncompressedSize)
                            {
                                blocksStream.Write(sharedUncompressedBuff, 0, uncompressedSize);
                            }
                            break;
                        case CompressionType.Lzham:
                            throw new IOException($"Unsupported block compression type: {compressionType}.\n");
                        default:
                            throw new IOException($"Unknown block compression type: {compressionType}.\nYou may try to specify the compression type manually.\n");
                    }
                    Logger.Debug(debugMsg);

                    if (numWrite != blockInfo.uncompressedSize)
                    {
                        var msg = $"{compressionType} block decompression error. {errorMsg}\nWrite {numWrite} bytes but expected {blockInfo.uncompressedSize} bytes.";
                        var exMsg = compressionType > CompressionType.Lz4HC || customBlockCompression != CompressionType.Auto
                            ? "Wrong compression type or block data might be encrypted."
                            : "Block data might be encrypted.";
                        throw new IOException($"{msg}\n{exMsg}\n");
                    }
                }
            }
            finally
            {
                if (sharedCompressedBuff != null)
                    BigArrayPool<byte>.Shared.Return(sharedCompressedBuff, clearArray: true);
                
                if (sharedUncompressedBuff != null)
                    BigArrayPool<byte>.Shared.Return(sharedUncompressedBuff, clearArray: true);
            }

            return blocksStream;
        }

        private void UnityCnCheck(FileReader reader, UnityVersion unityVer)
        {
            if ((m_Header.flags & ArchiveFlags.BlocksInfoAtTheEnd) != 0)
                return;

            var hasUnityCnFlag = false;
            if (!unityVer.IsStripped)
            {
                // https://issuetracker.unity3d.com/issues/files-within-assetbundles-do-not-start-on-aligned-boundaries-breaking-patching-on-nintendo-switch
                if (unityVer < 2020
                    || unityVer.IsInRange(2020, (2020, 3, 34))
                    || unityVer.IsInRange(2021, (2021, 3, 2))
                    || unityVer.IsInRange(2022, (2022, 1, 1)))
                {
                    hasUnityCnFlag = ((CnEncryptionFlags)m_Header.flags & CnEncryptionFlags.V1) != 0;
                }
                else
                {
                    hasUnityCnFlag = ((CnEncryptionFlags)m_Header.flags & CnEncryptionFlags.V2_V3) != 0;
                }
            }
            if (!hasUnityCnFlag)
                return;

            var pos = reader.Position;
            reader.Position += 70;
            try
            {
                ReadBlocksInfoAndDirectory(reader, unityVer, silent: true);
            }
            catch (Exception)
            {
                reader.Position = pos;
                return;
            }
            throw new NotSupportedException("Unsupported bundle file. UnityCN encryption was detected.");
        }

        private bool IsUncompressedBundle => m_BlocksInfo.All(x => (CompressionType)(x.flags & StorageBlockFlags.CompressionTypeMask) == CompressionType.None);

        /// <summary>
        /// 备份、临时文件、隐藏文件不应进入 UnityFS 目录，否则加载时会变成重复资产。
        /// </summary>
        public static bool IsJunkDirectoryNode(string relativePath)
        {
            var name = Path.GetFileName(relativePath ?? "");
            if (string.IsNullOrEmpty(name))
                return true;
            if (name[0] == '.')
                return true;
            if (name.IndexOf(".asbak", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (name.EndsWith(".tmp_pack", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        /// <summary>
        /// 把 Extract 得到的目录重新打成 UnityFS，header 字符串/版本从原始 Bundle 复制，块数据用 LZ4HC。
        /// 只回打原始目录里的节点，覆盖原文件，不会把 .asbak 等额外文件加成新资产。
        /// </summary>
        public static void PackDirectory(string unpackedDir, string originalBundlePath, string outputPath, CustomBundleOptions bundleOptions = null)
        {
            if (string.IsNullOrEmpty(unpackedDir) || !Directory.Exists(unpackedDir))
                throw new DirectoryNotFoundException(unpackedDir);
            if (!File.Exists(originalBundlePath))
                throw new FileNotFoundException("找不到原始 Bundle", originalBundlePath);

            if (bundleOptions?.Options == null)
                bundleOptions = new ImportOptions().BundleOptions;

            // 先读 header 原文，保证 unityVersion / unityRevision 字符串与原包一致。
            uint version;
            string unityVersion;
            string unityRevision;
            using (var headerReader = new FileReader(originalBundlePath))
            {
                var signature = headerReader.ReadStringToNull();
                if (signature != "UnityFS")
                    throw new InvalidDataException("原始文件不是 UnityFS，无法回打。");
                version = headerReader.ReadUInt32();
                unityVersion = headerReader.ReadStringToNull();
                unityRevision = headerReader.ReadStringToNull();
            }

            // 再解析原始目录：只打这些节点，丢掉解压目录里后来多出来的备份。
            var sourceNodes = new List<Node>();
            using (var dirReader = new FileReader(originalBundlePath))
            {
                var original = new BundleFile(dirReader, bundleOptions);
                if (original.DirectoryInfo != null)
                {
                    foreach (var node in original.DirectoryInfo)
                    {
                        if (node == null || string.IsNullOrEmpty(node.path) || IsJunkDirectoryNode(node.path))
                            continue;
                        sourceNodes.Add(node);
                    }
                }
            }
            if (sourceNodes.Count == 0)
                throw new InvalidDataException("原始 Bundle 没有可回打的文件。");

            var nodes = new List<Node>();
            using var data = new MemoryStream();
            foreach (var source in sourceNodes)
            {
                var rel = source.path.Replace('\\', '/');
                var diskPath = Path.Combine(unpackedDir, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(diskPath))
                    throw new FileNotFoundException("解压目录缺少原始 Bundle 中的文件", diskPath);
                var bytes = File.ReadAllBytes(diskPath);
                nodes.Add(new Node
                {
                    offset = data.Length,
                    size = bytes.Length,
                    flags = source.flags,
                    path = rel
                });
                data.Write(bytes, 0, bytes.Length);
            }

            const int blockSize = 0x20000;
            var raw = data.ToArray();
            var blocks = new List<StorageBlock>();
            var compressedBlocks = new List<byte[]>();
            for (var offset = 0; offset < raw.Length; offset += blockSize)
            {
                var len = Math.Min(blockSize, raw.Length - offset);
                var src = new byte[len];
                Buffer.BlockCopy(raw, offset, src, 0, len);
                var maxOut = LZ4Codec.MaximumOutputSize(len);
                var dst = new byte[maxOut];
                var written = LZ4Codec.Encode(src, 0, len, dst, 0, dst.Length, LZ4Level.L12_MAX);
                StorageBlockFlags blockFlags;
                byte[] payload;
                if (written <= 0 || written >= len)
                {
                    blockFlags = (StorageBlockFlags)CompressionType.None;
                    payload = src;
                }
                else
                {
                    blockFlags = (StorageBlockFlags)CompressionType.Lz4HC;
                    payload = new byte[written];
                    Buffer.BlockCopy(dst, 0, payload, 0, written);
                }
                blocks.Add(new StorageBlock
                {
                    uncompressedSize = (uint)len,
                    compressedSize = (uint)payload.Length,
                    flags = blockFlags
                });
                compressedBlocks.Add(payload);
            }

            // blocksInfo 未压缩布局（与读取时一致，大端）
            byte[] blocksInfoUncompressed;
            using (var info = new MemoryStream())
            {
                info.Write(new byte[16], 0, 16);
                WriteUInt32Be(info, (uint)blocks.Count);
                foreach (var block in blocks)
                {
                    WriteUInt32Be(info, block.uncompressedSize);
                    WriteUInt32Be(info, block.compressedSize);
                    WriteUInt16Be(info, (ushort)block.flags);
                }
                WriteUInt32Be(info, (uint)nodes.Count);
                foreach (var node in nodes)
                {
                    WriteInt64Be(info, node.offset);
                    WriteInt64Be(info, node.size);
                    WriteUInt32Be(info, node.flags);
                    var pathBytes = Encoding.UTF8.GetBytes(node.path);
                    info.Write(pathBytes, 0, pathBytes.Length);
                    info.WriteByte(0);
                }
                blocksInfoUncompressed = info.ToArray();
            }

            var infoDst = new byte[LZ4Codec.MaximumOutputSize(blocksInfoUncompressed.Length)];
            var infoWritten = LZ4Codec.Encode(blocksInfoUncompressed, 0, blocksInfoUncompressed.Length, infoDst, 0, infoDst.Length, LZ4Level.L12_MAX);
            byte[] blocksInfoCompressed;
            var infoCompression = CompressionType.Lz4HC;
            if (infoWritten <= 0 || infoWritten >= blocksInfoUncompressed.Length)
            {
                infoCompression = CompressionType.None;
                blocksInfoCompressed = blocksInfoUncompressed;
            }
            else
            {
                blocksInfoCompressed = new byte[infoWritten];
                Buffer.BlockCopy(infoDst, 0, blocksInfoCompressed, 0, infoWritten);
            }

            var archiveFlags = (uint)infoCompression | (uint)ArchiveFlags.BlocksAndDirectoryInfoCombined;
            var tempPath = outputPath + ".tmp_pack";
            using (var fs = File.Create(tempPath))
            {
                WriteCString(fs, "UnityFS");
                WriteUInt32Be(fs, version);
                WriteCString(fs, unityVersion ?? "5.x.x");
                WriteCString(fs, unityRevision ?? "0.0.0");
                var sizePos = fs.Position;
                WriteInt64Be(fs, 0);
                WriteUInt32Be(fs, (uint)blocksInfoCompressed.Length);
                WriteUInt32Be(fs, (uint)blocksInfoUncompressed.Length);
                WriteUInt32Be(fs, archiveFlags);
                if (version >= 7)
                    Align(fs, 16);

                fs.Write(blocksInfoCompressed, 0, blocksInfoCompressed.Length);
                foreach (var payload in compressedBlocks)
                    fs.Write(payload, 0, payload.Length);

                var size = fs.Length;
                fs.Position = sizePos;
                WriteInt64Be(fs, size);
            }

            if (File.Exists(outputPath))
                File.Delete(outputPath);
            File.Move(tempPath, outputPath);
        }

        private static void WriteCString(Stream stream, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value ?? "");
            stream.Write(bytes, 0, bytes.Length);
            stream.WriteByte(0);
        }

        private static void Align(Stream stream, int alignment)
        {
            var mod = stream.Position % alignment;
            if (mod == 0)
                return;
            var pad = new byte[alignment - (int)mod];
            stream.Write(pad, 0, pad.Length);
        }

        private static void WriteUInt16Be(Stream stream, ushort value)
        {
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)value);
        }

        private static void WriteUInt32Be(Stream stream, uint value)
        {
            stream.WriteByte((byte)(value >> 24));
            stream.WriteByte((byte)(value >> 16));
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)value);
        }

        private static void WriteInt64Be(Stream stream, long value)
        {
            WriteUInt32Be(stream, (uint)((ulong)value >> 32));
            WriteUInt32Be(stream, (uint)value);
        }
    }
}
