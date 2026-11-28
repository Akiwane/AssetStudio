using AssetStudio;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Object = AssetStudio.Object;

namespace AssetStudioAvalonia
{
    /// <summary>
    /// 把贴图写成全透明并写回磁盘；若源是 Bundle 则由 GUI 再打回 UnityFS。
    /// </summary>
    internal static class TextureDiskPatch
    {
        public static bool IsImageAsset(AssetItem asset)
        {
            if (asset == null)
                return false;
            return asset.Type is ClassIDType.Texture2D
                or ClassIDType.Texture2DArrayImage
                or ClassIDType.Sprite;
        }

        public static Texture2D ResolveTexture(AssetItem asset)
        {
            if (asset?.Asset == null)
                return null;
            switch (asset.Type)
            {
                case ClassIDType.Texture2D:
                case ClassIDType.Texture2DArrayImage:
                    return asset.Asset as Texture2D;
                case ClassIDType.Sprite:
                    if (asset.Asset is Sprite sprite && sprite.m_RD?.texture != null && sprite.m_RD.texture.TryGet(out Texture2D tex))
                        return tex;
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>
        /// 像素在 Bundle 内存流、或 SerializedFile 不在磁盘时，需要先 Extract。
        /// </summary>
        public static bool NeedsExtract(Texture2D texture, out string bundlePath)
        {
            bundlePath = null;
            if (texture == null)
                return false;

            var onDisk = texture.image_data != null && texture.image_data.TryGetDiskPath(out _);
            var serializedOnDisk = texture.reader?.BaseStream is FileStream;
            if (onDisk && serializedOnDisk)
                return false;

            var path = texture.assetsFile?.originalPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                path = texture.assetsFile?.fullName;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return false;

            bundlePath = path;
            return true;
        }

        /// <summary>
        /// 若当前加载的是 *_unpacked 目录（含临时目录），找回原始 Bundle 路径。
        /// </summary>
        public static bool TryFindBundleToRepack(SerializedFile assetsFile, out string bundlePath, out string unpackedDir)
        {
            bundlePath = null;
            unpackedDir = null;
            if (assetsFile == null)
                return false;

            foreach (var kv in SessionFileBackup.UnpackDirectories)
            {
                var registered = kv.Value;
                if (string.IsNullOrEmpty(registered) || !Directory.Exists(registered))
                    continue;
                var fullName = assetsFile.fullName ?? "";
                if (fullName.StartsWith(registered, StringComparison.OrdinalIgnoreCase)
                    || (assetsFile.originalPath ?? "").StartsWith(registered, StringComparison.OrdinalIgnoreCase))
                {
                    bundlePath = kv.Key;
                    unpackedDir = registered;
                    return File.Exists(bundlePath);
                }
            }

            if (!string.IsNullOrEmpty(assetsFile.originalPath)
                && File.Exists(assetsFile.originalPath)
                && !IsUnpackedPath(assetsFile.originalPath))
            {
                var dir = Path.GetDirectoryName(assetsFile.originalPath);
                unpackedDir = Path.Combine(dir ?? "", Path.GetFileName(assetsFile.originalPath) + "_unpacked");
                if (Directory.Exists(unpackedDir))
                {
                    bundlePath = assetsFile.originalPath;
                    return true;
                }
            }

            var start = assetsFile.fullName;
            var current = Path.GetDirectoryName(start);
            while (!string.IsNullOrEmpty(current))
            {
                if (current.EndsWith("_unpacked", StringComparison.OrdinalIgnoreCase))
                {
                    unpackedDir = current;
                    var parent = Path.GetDirectoryName(current);
                    var bundleName = Path.GetFileName(current);
                    bundleName = bundleName.Substring(0, bundleName.Length - "_unpacked".Length);
                    bundlePath = Path.Combine(parent ?? "", bundleName);
                    return File.Exists(bundlePath);
                }
                current = Path.GetDirectoryName(current);
            }
            return false;
        }

        private static bool IsUnpackedPath(string path)
            => (path ?? "").IndexOf("_unpacked", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>将纹理写回为全透明像素，并同步当前对象的格式和数据位置。</summary>
        /// <param name="texture">待写回的纹理。</param>
        /// <param name="error">写回失败时的错误信息。</param>
        /// <returns>写回成功时返回 true。</returns>
        public static bool TryMakeTransparent(Texture2D texture, out string error)
        {
            error = null;
            if (texture?.image_data == null || texture.image_data.Size <= 0)
            {
                error = "贴图没有可写的 image_data。";
                return false;
            }

            if (!TryEncodeTransparent(texture, out var payload, out var newFormat, out var formatChanged, out error))
                return false;

            if (!texture.image_data.TryGetDiskPath(out var dataPath))
            {
                error = "贴图像素在内存 Bundle 流中，无法写回。请先 Extract 再加载解压后的文件。";
                return false;
            }

            if (formatChanged && texture.type == ClassIDType.Texture2DArrayImage)
            {
                error = "Texture2DArray 图层不能改格式，且原格式无法等长透明化。";
                return false;
            }

            var sameLength = payload.Length == texture.image_data.Size;
            var streamed = !string.IsNullOrEmpty(texture.m_StreamData?.path);
            var resizeInline = !sameLength && !streamed;
            FieldOffsets fields = default;
            if (formatChanged)
            {
                if (!LocateFields(texture, out fields, out error))
                    return false;
                var assetsPathCheck = texture.assetsFile?.fullName;
                if (string.IsNullOrEmpty(assetsPathCheck) || !File.Exists(assetsPathCheck))
                {
                    error = "找不到 SerializedFile，无法更新 TextureFormat。";
                    return false;
                }
                if (!(texture.reader?.BaseStream is FileStream))
                {
                    error = "SerializedFile 不在磁盘上，无法改格式写回。请先 Extract。";
                    return false;
                }
                if (resizeInline && texture.reader.m_Version < SerializedFileFormatVersion.Unknown_9)
                {
                    error = "此旧版 SerializedFile 的对象表位于文件末尾，无法调整内嵌贴图大小。";
                    return false;
                }
            }
            else if (!sameLength)
            {
                error = $"透明数据长度 {payload.Length} 与原文 {texture.image_data.Size} 不一致。";
                return false;
            }

            try
            {
                var assetsPath = texture.assetsFile?.fullName;
                // 工作区原文件改写前备份到临时目录；unpacked 产物本身会在回打后删除。
                if (!IsUnpackedPath(dataPath))
                    SessionFileBackup.Backup(dataPath);
                if (formatChanged && !string.IsNullOrEmpty(assetsPath)
                    && !string.Equals(assetsPath, dataPath, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(assetsPath)
                    && !IsUnpackedPath(assetsPath))
                    SessionFileBackup.Backup(assetsPath);

                if (resizeInline)
                {
                    RewriteInlineTexture(texture, assetsPath, fields, payload, newFormat);
                    return true;
                }

                if (sameLength)
                {
                    WriteBytes(dataPath, texture.image_data.Offset, payload);
                }
                else
                {
                    var newOffset = new FileInfo(dataPath).Length;
                    AppendBytes(dataPath, payload);
                    var endian = texture.reader.Endian;
                    WriteInt32(assetsPath, fields.FormatOffset, (int)newFormat, endian);
                    WriteUInt32(assetsPath, fields.CompleteImageSizeOffset, (uint)payload.Length, endian);
                    WriteStreamOffset(assetsPath, fields.StreamOffsetField, newOffset, fields.StreamOffsetIsInt64, endian);
                    WriteUInt32(assetsPath, fields.StreamSizeField, (uint)payload.Length, endian);
                    texture.image_data.Offset = newOffset;
                    texture.image_data.Size = payload.Length;
                    texture.m_StreamData.offset = newOffset;
                    texture.m_StreamData.size = (uint)payload.Length;
                    texture.m_TextureFormat = newFormat;
                    texture.m_CompleteImageSize = (uint)payload.Length;
                    return true;
                }

                if (formatChanged)
                {
                    var endian = texture.reader.Endian;
                    WriteInt32(assetsPath, fields.FormatOffset, (int)newFormat, endian);
                    WriteUInt32(assetsPath, fields.CompleteImageSizeOffset, (uint)payload.Length, endian);
                    texture.m_TextureFormat = newFormat;
                    texture.m_CompleteImageSize = (uint)payload.Length;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 有 alpha 的格式填零或透明块；无 alpha 则改为 RGBA32 全透明 mip 链。
        /// </summary>
        private static bool TryEncodeTransparent(Texture2D texture, out byte[] payload, out TextureFormat newFormat, out bool formatChanged, out string error)
        {
            payload = null;
            newFormat = texture.m_TextureFormat;
            formatChanged = false;
            error = null;
            var format = texture.m_TextureFormat;
            var size = texture.image_data.Size;

            switch (format)
            {
                case TextureFormat.DXT1Crunched:
                case TextureFormat.DXT5Crunched:
                case TextureFormat.ETC_RGB4Crunched:
                case TextureFormat.ETC2_RGBA8Crunched:
                    error = $"不支持 Crunch 压缩格式 {format}。";
                    return false;
                case TextureFormat.RGBA32:
                case TextureFormat.ARGB32:
                case TextureFormat.BGRA32:
                case TextureFormat.RGBA4444:
                case TextureFormat.ARGB4444:
                case TextureFormat.Alpha8:
                case TextureFormat.RGBA64:
                case TextureFormat.RGBAHalf:
                case TextureFormat.RGBAFloat:
                case TextureFormat.ARGBFloat:
                case TextureFormat.DXT5:
                case TextureFormat.DXT3:
                case TextureFormat.ATC_RGBA8:
                case TextureFormat.ETC2_RGBA8:
                case TextureFormat.ETC2_RGBA1:
                case TextureFormat.PVRTC_RGBA2:
                case TextureFormat.PVRTC_RGBA4:
                case TextureFormat.BC7:
                    payload = new byte[size];
                    return true;
                case TextureFormat.ASTC_RGBA_4x4:
                case TextureFormat.ASTC_RGBA_5x5:
                case TextureFormat.ASTC_RGBA_6x6:
                case TextureFormat.ASTC_RGBA_8x8:
                case TextureFormat.ASTC_RGBA_10x10:
                case TextureFormat.ASTC_RGBA_12x12:
                case TextureFormat.ASTC_HDR_4x4:
                case TextureFormat.ASTC_HDR_5x5:
                case TextureFormat.ASTC_HDR_6x6:
                case TextureFormat.ASTC_HDR_8x8:
                case TextureFormat.ASTC_HDR_10x10:
                case TextureFormat.ASTC_HDR_12x12:
                    payload = CreateAstcTransparent(size);
                    return true;
                default:
                    formatChanged = true;
                    newFormat = TextureFormat.RGBA32;
                    payload = CreateRgba32Transparent(texture);
                    return payload != null && payload.Length > 0;
            }
        }

        /// <summary>
        /// 把当前贴图再编码成全透明并写入已加载的内存流，刷新预览。
        /// </summary>
        public static bool TryRefreshInMemory(Texture2D texture)
        {
            if (texture?.image_data == null || texture.image_data.Size <= 0)
                return false;
            if (!TryEncodeTransparent(texture, out var payload, out _, out var formatChanged, out _))
                return false;
            if (formatChanged || payload.Length != texture.image_data.Size)
                return false;
            return texture.image_data.TryOverwrite(payload);
        }

        private static byte[] CreateAstcTransparent(int size)
        {
            var block = new byte[]
            {
                0xFC, 0xFD, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
            };
            var data = new byte[size];
            for (var i = 0; i + 16 <= size; i += 16)
                Buffer.BlockCopy(block, 0, data, i, 16);
            return data;
        }

        private static byte[] CreateRgba32Transparent(Texture2D texture)
        {
            var mipCount = texture.m_MipCount;
            if (mipCount <= 0)
                mipCount = texture.m_MipMap ? 32 : 1;
            var w = Math.Max(1, texture.m_Width);
            var h = Math.Max(1, texture.m_Height);
            var chunks = new List<byte[]>();
            var total = 0;
            for (var i = 0; i < mipCount && (w > 0 || h > 0); i++)
            {
                var cw = Math.Max(1, w);
                var ch = Math.Max(1, h);
                var len = cw * ch * 4;
                chunks.Add(new byte[len]);
                total += len;
                if (cw == 1 && ch == 1 && i > 0)
                    break;
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }
            var data = new byte[total];
            var offset = 0;
            foreach (var chunk in chunks)
            {
                Buffer.BlockCopy(chunk, 0, data, offset, chunk.Length);
                offset += chunk.Length;
            }
            return data;
        }

        private struct FieldOffsets
        {
            public long FormatOffset;
            public long CompleteImageSizeOffset;
            public long InlineSizeOffset;
            public long StreamOffsetField;
            public long StreamSizeField;
            public bool StreamOffsetIsInt64;
        }

        /// <summary>
        /// 定位并验证 Texture2D 中可写回的定长字段。
        /// </summary>
        /// <param name="texture">待写回的纹理。</param>
        /// <param name="fields">通过验证的字段偏移。</param>
        /// <param name="error">读取失败或偏移不匹配时的错误信息。</param>
        /// <returns>成功定位时返回 true。</returns>
        private static bool LocateFields(Texture2D texture, out FieldOffsets fields, out string error)
        {
            fields = default;
            error = null;
            var reader = texture.reader;
            if (reader == null)
            {
                error = "ObjectReader 不可用。";
                return false;
            }

            var saved = reader.Position;
            try
            {
                reader.Reset();
                if (reader.platform == BuildTarget.NoTarget)
                    reader.ReadUInt32();
                if (reader.platform == BuildTarget.NoTarget)
                {
                    _ = new PPtr<EditorExtension>(reader);
                    _ = new PPtr<Object>(reader);
                }

                reader.ReadAlignedString();
                var version = reader.version;
                if (version >= (2017, 3))
                {
                    if (version < (2023, 2))
                    {
                        reader.ReadInt32();
                        reader.ReadBoolean();
                    }
                    if (version >= (2020, 2))
                        reader.ReadBoolean();
                    reader.AlignStream();
                }

                reader.ReadInt32();
                reader.ReadInt32();
                fields.CompleteImageSizeOffset = reader.Position;
                var completeImageSize = reader.ReadUInt32();
                if (version >= 2020)
                    reader.ReadInt32();
                var format = Texture2D.ReadTextureFormat(reader, out fields.FormatOffset, out _);
                if (format != texture.m_TextureFormat || completeImageSize != texture.m_CompleteImageSize)
                {
                    error = "Texture2D 的格式或大小与已加载的纹理不匹配。";
                    return false;
                }
                if (version < (5, 2))
                    reader.ReadBoolean();
                else
                    reader.ReadInt32();
                if (version >= (2, 6))
                    reader.ReadBoolean();
                if (version >= 2020)
                    reader.ReadBoolean();
                if (version >= (2019, 3))
                {
                    if (version >= (2022, 2))
                    {
                        reader.ReadBoolean();
                        reader.AlignStream();
                    }
                    else
                        reader.ReadBoolean();
                }
                if (version.IsInRange(3, (5, 5)))
                    reader.ReadBoolean();
                if (version >= (2022, 2))
                    reader.ReadAlignedString();
                if (version >= (2018, 2))
                    reader.ReadBoolean();
                reader.AlignStream();
                if (version >= (2018, 2))
                    reader.ReadInt32();
                reader.ReadInt32();
                reader.ReadInt32();
                _ = new GLTextureSettings(reader);
                if (version >= 3)
                    reader.ReadInt32();
                if (version >= (3, 5))
                    reader.ReadInt32();
                if (version >= (2020, 2))
                {
                    reader.ReadUInt8Array();
                    reader.AlignStream();
                }

                fields.InlineSizeOffset = reader.Position;
                var imageDataSize = reader.ReadInt32();
                if (string.IsNullOrEmpty(texture.m_StreamData?.path))
                {
                    if (imageDataSize == texture.image_data.Size && reader.Position == texture.image_data.Offset)
                        return true;
                }
                else if (imageDataSize == 0 && version >= (5, 3))
                {
                    fields.StreamOffsetIsInt64 = version >= 2020;
                    fields.StreamOffsetField = reader.Position;
                    fields.StreamSizeField = reader.Position + (fields.StreamOffsetIsInt64 ? sizeof(long) : sizeof(uint));
                    var streamData = new StreamingInfo(reader);
                    if (streamData.offset == texture.image_data.Offset && streamData.size == texture.image_data.Size &&
                        streamData.path == texture.m_StreamData.path)
                        return true;
                }

                error = "Texture2D 的像素数据位置与已加载的纹理不匹配。";
                return false;
            }
            catch (Exception ex)
            {
                error = "无法定位 Texture2D 字段偏移: " + ex.Message;
                return false;
            }
            finally
            {
                reader.Position = saved;
            }
        }

        /// <summary>追加尺寸变化后的内嵌纹理对象，并更新原对象的索引。</summary>
        /// <param name="texture">待替换的纹理对象。</param>
        /// <param name="path">序列化文件路径。</param>
        /// <param name="fields">原纹理的字段位置。</param>
        /// <param name="payload">替换后的像素数据。</param>
        /// <param name="format">替换后的纹理格式。</param>
        private static void RewriteInlineTexture(Texture2D texture, string path, FieldOffsets fields, byte[] payload, TextureFormat format)
        {
            var reader = texture.reader;
            var info = reader.Info;
            var header = texture.assetsFile.header;
            var oldStart = info.byteStart;
            var oldEnd = oldStart + info.byteSize;
            var oldPixelEnd = texture.image_data.Offset + texture.image_data.Size;
            var prefixSize = checked((int)(texture.image_data.Offset - oldStart));
            if (prefixSize < sizeof(uint) || oldPixelEnd > oldEnd)
                throw new InvalidDataException("内嵌贴图的像素范围超过了对象边界。");

            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            var oldFileSize = file.Length;
            if (oldFileSize != header.m_FileSize || oldEnd > oldFileSize)
                throw new InvalidDataException("SerializedFile 大小已变更，请重新加载后再写回。");

            // TypelessData 的像素后按 4 字节对齐，保留其后的流信息等字段。
            var suffixStart = Math.Min((oldPixelEnd + 3) & ~3L, oldEnd);
            var prefix = new byte[prefixSize];
            var suffix = new byte[checked((int)(oldEnd - suffixStart))];
            file.Position = oldStart;
            file.ReadExactly(prefix);
            file.Position = suffixStart;
            file.ReadExactly(suffix);
            var endian = reader.Endian;
            EncodeUInt32(prefix.AsSpan((int)(fields.FormatOffset - oldStart)), (uint)format, endian);
            EncodeUInt32(prefix.AsSpan((int)(fields.CompleteImageSizeOffset - oldStart)), (uint)payload.Length, endian);
            EncodeUInt32(prefix.AsSpan((int)(fields.InlineSizeOffset - oldStart)), (uint)payload.Length, endian);

            // 保持对象原有的 8 字节对齐余数，其他对象及 PathID 不需要调整。
            var newStart = oldFileSize + ((oldStart - oldFileSize) & 7);
            var objectSize = checked((uint)(prefixSize + (long)payload.Length + suffix.Length));
            var newFileSize = newStart + objectSize;
            var largeFile = header.m_Version >= SerializedFileFormatVersion.LargeFilesSupport;
            var offsetSize = largeFile ? sizeof(long) : sizeof(uint);
            var fileSizePosition = largeFile ? 24 : 4;
            Span<byte> objectEntry = stackalloc byte[offsetSize + sizeof(uint)];
            Span<byte> fileSizeEntry = stackalloc byte[offsetSize];
            EncodeOffset(objectEntry[..offsetSize], newStart - header.m_DataOffset, endian);
            EncodeUInt32(objectEntry[offsetSize..], objectSize, endian);
            EncodeOffset(fileSizeEntry, newFileSize, EndianType.BigEndian);

            Span<byte> originalObjectEntry = stackalloc byte[objectEntry.Length];
            Span<byte> originalFileSizeEntry = stackalloc byte[fileSizeEntry.Length];
            file.Position = info.byteStartFieldPosition;
            file.ReadExactly(originalObjectEntry);
            file.Position = fileSizePosition;
            file.ReadExactly(originalFileSizeEntry);

            try
            {
                file.Position = newStart;
                file.Write(prefix);
                file.Write(payload);
                file.Write(suffix);
                file.Position = info.byteStartFieldPosition;
                file.Write(objectEntry);
                file.Position = fileSizePosition;
                file.Write(fileSizeEntry);
                file.Flush(true);
            }
            catch
            {
                file.Position = info.byteStartFieldPosition;
                file.Write(originalObjectEntry);
                file.Position = fileSizePosition;
                file.Write(originalFileSizeEntry);
                file.SetLength(oldFileSize);
                file.Flush(true);
                throw;
            }

            header.m_FileSize = newFileSize;
            info.byteStart = reader.byteStart = newStart;
            info.byteSize = reader.byteSize = texture.byteSize = objectSize;
            texture.image_data.Offset = newStart + prefixSize;
            texture.image_data.Size = payload.Length;
            texture.m_TextureFormat = format;
            texture.m_CompleteImageSize = (uint)payload.Length;
        }

        /// <summary>按序列化文件的字段宽度和字节序编码偏移或文件大小。</summary>
        /// <param name="field">四或八字节的目标字段。</param>
        /// <param name="value">要编码的文件位置或长度。</param>
        /// <param name="endian">字段的字节序。</param>
        private static void EncodeOffset(Span<byte> field, long value, EndianType endian)
        {
            if (field.Length == sizeof(uint))
                EncodeUInt32(field, checked((uint)value), endian);
            else if (endian == EndianType.BigEndian)
                BinaryPrimitives.WriteInt64BigEndian(field, value);
            else
                BinaryPrimitives.WriteInt64LittleEndian(field, value);
        }

        /// <summary>按字段的字节序编码四字节无符号整数。</summary>
        /// <param name="field">目标字段。</param>
        /// <param name="value">要编码的值。</param>
        /// <param name="endian">字段的字节序。</param>
        private static void EncodeUInt32(Span<byte> field, uint value, EndianType endian)
        {
            if (endian == EndianType.BigEndian)
                BinaryPrimitives.WriteUInt32BigEndian(field, value);
            else
                BinaryPrimitives.WriteUInt32LittleEndian(field, value);
        }

        private static void WriteBytes(string path, long offset, byte[] data)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            fs.Seek(offset, SeekOrigin.Begin);
            fs.Write(data, 0, data.Length);
            fs.Flush(true);
        }

        private static void AppendBytes(string path, byte[] data)
        {
            using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            fs.Write(data, 0, data.Length);
            fs.Flush(true);
        }

        private static void WriteInt32(string path, long offset, int value, EndianType endian)
        {
            var buf = new byte[4];
            if (endian == EndianType.BigEndian)
                BinaryPrimitives.WriteInt32BigEndian(buf, value);
            else
                BinaryPrimitives.WriteInt32LittleEndian(buf, value);
            WriteBytes(path, offset, buf);
        }

        private static void WriteUInt32(string path, long offset, uint value, EndianType endian)
            => WriteInt32(path, offset, unchecked((int)value), endian);

        private static void WriteStreamOffset(string path, long offset, long value, bool isInt64, EndianType endian)
        {
            if (!isInt64)
            {
                WriteUInt32(path, offset, (uint)value, endian);
                return;
            }
            var buf = new byte[8];
            if (endian == EndianType.BigEndian)
                BinaryPrimitives.WriteInt64BigEndian(buf, value);
            else
                BinaryPrimitives.WriteInt64LittleEndian(buf, value);
            WriteBytes(path, offset, buf);
        }
    }
}
