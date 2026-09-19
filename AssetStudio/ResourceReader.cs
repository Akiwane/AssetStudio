using System.IO;

namespace AssetStudio
{
    public class ResourceReader
    {
        private bool needSearch;
        private string path;
        private SerializedFile assetsFile;
        private long size;
        private BinaryReader reader;

        public int Size
        {
            get => (int)size;
            set => size = value;
        }
        public long Offset { get; set; }

        public ResourceReader() { }

        public ResourceReader(string path, SerializedFile assetsFile, long offset, long size)
        {
            needSearch = true;
            this.path = path;
            this.assetsFile = assetsFile;
            this.Offset = offset;
            this.size = size;
        }

        public ResourceReader(BinaryReader reader, long offset, long size)
        {
            this.reader = reader;
            this.Offset = offset;
            this.size = size;
        }

        private BinaryReader GetReader()
        {
            if (needSearch)
            {
                var resourceFileName = Path.GetFileName(path);
                if (assetsFile.assetsManager.resourceFileReaders.TryGetValue(resourceFileName, out reader))
                {
                    needSearch = false;
                    return reader;
                }
                var assetsFileDirectory = Path.GetDirectoryName(assetsFile.fullName);
                var resourceFilePath = Path.Combine(assetsFileDirectory, resourceFileName);
                if (!File.Exists(resourceFilePath))
                {
                    var findFiles = Directory.GetFiles(assetsFileDirectory, resourceFileName, SearchOption.AllDirectories);
                    if (findFiles.Length > 0)
                    {
                        resourceFilePath = findFiles[0];
                    }
                }
                if (File.Exists(resourceFilePath))
                {
                    needSearch = false;
                    if (assetsFile.assetsManager.resourceFileReaders.TryGetValue(resourceFileName, out reader))
                    {
                        return reader;
                    }
                    reader = new BinaryReader(File.Open(resourceFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                    assetsFile.assetsManager.resourceFileReaders.TryAdd(resourceFileName, reader);
                    return reader;
                }
                throw new FileNotFoundException($"Can't find the resource file {resourceFileName}");
            }
            else
            {
                return reader;
            }
        }

        public byte[] GetData()
        {
            var binaryReader = GetReader();
            lock (binaryReader)
            {
                binaryReader.BaseStream.Position = Offset;
                return binaryReader.ReadBytes((int)size);
            }
        }

        public int GetData(byte[] buff, int startIndex = 0)
        {
            int dataLen;
            var binaryReader = GetReader();
            lock (binaryReader)
            {
                binaryReader.BaseStream.Position = Offset;
                dataLen = binaryReader.Read(buff, startIndex, (int)size);
            }
            return dataLen;
        }

        /// <summary>
        /// 等长覆盖内存中的像素，用于写回 Bundle 后刷新当前预览，不必重新导入。
        /// </summary>
        public bool TryOverwrite(byte[] data)
        {
            if (data == null || data.Length != size)
                return false;
            try
            {
                var binaryReader = GetReader();
                var stream = binaryReader?.BaseStream;
                if (stream == null || !stream.CanSeek || !stream.CanWrite)
                    return false;
                lock (binaryReader)
                {
                    stream.Position = Offset;
                    stream.Write(data, 0, data.Length);
                    stream.Flush();
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void WriteData(string path)
        {
            var binaryReader = GetReader();
            binaryReader.BaseStream.Position = Offset;
            using (var writer = File.OpenWrite(path))
            {
                binaryReader.BaseStream.CopyTo(writer, size);
            }
        }

        /// <summary>
        /// 解析 image_data 所在的磁盘路径；内存流（未解压的 Bundle）返回 false。
        /// </summary>
        public bool TryGetDiskPath(out string diskPath)
        {
            diskPath = null;
            try
            {
                var binaryReader = GetReader();
                if (binaryReader?.BaseStream is FileStream fileStream)
                {
                    diskPath = fileStream.Name;
                    return !string.IsNullOrEmpty(diskPath) && File.Exists(diskPath);
                }
            }
            catch
            {
                return false;
            }
            return false;
        }
    }
}
