using ApkQuickReader;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace ApkShellext2.Tests
{
    [CollectionDefinition("RegistrySettings", DisableParallelization = true)]
    public class RegistrySettingsCollection
    {
    }

    internal sealed class RegistryScope : IDisposable
    {
        private const string SubKeyPath = @"SOFTWARE\ApkShellext2";
        private readonly Dictionary<string, object> _originalValues = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private readonly bool _keyExisted;

        public RegistryScope(params string[] keysToTrack)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SubKeyPath, false))
            {
                _keyExisted = key != null;
                foreach (string name in keysToTrack)
                {
                    _originalValues[name] = key != null ? key.GetValue(name, null) : null;
                }
            }
        }

        public void SetString(string name, string value)
        {
            if (!_originalValues.ContainsKey(name))
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SubKeyPath, false))
                {
                    _originalValues[name] = key != null ? key.GetValue(name, null) : null;
                }
            }

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SubKeyPath))
            {
                if (value == null)
                    key.DeleteValue(name, false);
                else
                    key.SetValue(name, value);
            }
        }

        public void Dispose()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SubKeyPath, true))
            {
                if (key == null)
                    return;

                foreach (KeyValuePair<string, object> kvp in _originalValues)
                {
                    if (kvp.Value == null)
                        key.DeleteValue(kvp.Key, false);
                    else
                        key.SetValue(kvp.Key, kvp.Value);
                }
            }

            if (!_keyExisted)
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SubKeyPath, false))
                    {
                        if (key != null && key.ValueCount == 0 && key.SubKeyCount == 0)
                        {
                            Registry.CurrentUser.DeleteSubKey(SubKeyPath, false);
                        }
                    }
                }
                catch
                {
                }
            }
        }
    }

    internal sealed class TempDirectory : IDisposable
    {
        public string Path { get; }

        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ApkShellext2Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string WriteFile(string fileName, byte[] content)
        {
            string fullPath = System.IO.Path.Combine(Path, fileName);
            File.WriteAllBytes(fullPath, content);
            return fullPath;
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                    Directory.Delete(Path, true);
            }
            catch
            {
            }
        }
    }

    internal static class ZipFixtureHelper
    {
        public static byte[] CreateZip(params (string Name, byte[] Content)[] entries)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZipArchive archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var item in entries)
                    {
                        ZipArchiveEntry entry = archive.CreateEntry(item.Name, CompressionLevel.Fastest);
                        using (Stream entryStream = entry.Open())
                        {
                            entryStream.Write(item.Content, 0, item.Content.Length);
                        }
                    }
                }
                return ms.ToArray();
            }
        }

        public static byte[] CreateSolidPng(int width, int height, Color color)
        {
            using (Bitmap bmp = new Bitmap(width, height))
            using (Graphics g = Graphics.FromImage(bmp))
            using (SolidBrush brush = new SolidBrush(color))
            using (MemoryStream ms = new MemoryStream())
            {
                g.FillRectangle(brush, 0, 0, width, height);
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    internal sealed class BinaryXmlBuilder
    {
        private readonly bool _utf8;
        private readonly List<string> _strings = new List<string>();
        private readonly List<uint> _resourceMap = new List<uint>();
        private readonly List<byte[]> _chunks = new List<byte[]>();

        public BinaryXmlBuilder(bool utf8 = true)
        {
            _utf8 = utf8;
        }

        public uint AddString(string value)
        {
            int idx = _strings.IndexOf(value);
            if (idx >= 0)
                return (uint)idx;
            _strings.Add(value);
            return (uint)(_strings.Count - 1);
        }

        /// <summary>
        /// Explicitly appends a string (even duplicate or empty) at a new index.
        /// Useful for testing empty-string -> resMap / unknown fallback.
        /// </summary>
        public uint AppendRawString(string value)
        {
            _strings.Add(value);
            return (uint)(_strings.Count - 1);
        }

        public void SetResourceMap(params uint[] resourceIds)
        {
            _resourceMap.Clear();
            _resourceMap.AddRange(resourceIds);
        }

        public void AddRawChunk(byte[] chunkBytes)
        {
            _chunks.Add(chunkBytes);
        }

        public void StartElement(string name, params (string Name, DATA_TYPE Type, uint Data)[] attributes)
        {
            uint nameIdx = AddString(name);
            var indexedAttrs = new (uint NameIdx, DATA_TYPE Type, uint Data)[attributes.Length];
            for (int i = 0; i < attributes.Length; i++)
            {
                indexedAttrs[i] = (AddString(attributes[i].Name), attributes[i].Type, attributes[i].Data);
            }
            StartElementByIndex(nameIdx, indexedAttrs);
        }

        public void StartElementByIndex(uint nameIdx, params (uint NameIdx, DATA_TYPE Type, uint Data)[] attributes)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                const ushort headerSize = 16;
                int chunkSize = headerSize + 20 + attributes.Length * 20;
                bw.Write((ushort)RES_TYPE.RES_XML_START_ELEMENT_TYPE);
                bw.Write(headerSize);
                bw.Write(chunkSize);
                bw.Write((uint)1);          // lineNumber
                bw.Write(0xFFFFFFFFu);      // comment

                bw.Write(0xFFFFFFFFu);      // ns
                bw.Write(nameIdx);          // name
                bw.Write((ushort)20);       // attributeStart (relative to body start)
                bw.Write((ushort)20);       // attributeSize
                bw.Write((ushort)attributes.Length);
                bw.Write((ushort)0);        // idIndex
                bw.Write((ushort)0);        // classIndex
                bw.Write((ushort)0);        // styleIndex

                foreach (var attr in attributes)
                {
                    bw.Write(0xFFFFFFFFu);  // ns
                    bw.Write(attr.NameIdx); // name
                    uint rawVal = attr.Type == DATA_TYPE.TYPE_STRING ? attr.Data : 0xFFFFFFFFu;
                    bw.Write(rawVal);       // rawValue
                    bw.Write((ushort)8);    // Res_value.size
                    bw.Write((byte)0);      // Res_value.res0
                    bw.Write((byte)attr.Type);
                    bw.Write(attr.Data);
                }

                _chunks.Add(ms.ToArray());
            }
        }

        public void EndElement(string name)
        {
            uint nameIdx = AddString(name);
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((ushort)RES_TYPE.RES_XML_END_ELEMENT_TYPE);
                bw.Write((ushort)16);
                bw.Write(24);
                bw.Write((uint)1);
                bw.Write(0xFFFFFFFFu);
                bw.Write(0xFFFFFFFFu);
                bw.Write(nameIdx);
                _chunks.Add(ms.ToArray());
            }
        }

        public byte[] Build()
        {
            byte[] stringPool = BuildStringPool(_strings, _utf8);
            byte[] resMapChunk = BuildResMapChunk(_resourceMap);

            int bodyLen = stringPool.Length + resMapChunk.Length;
            foreach (byte[] chunk in _chunks)
                bodyLen += chunk.Length;

            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((ushort)RES_TYPE.RES_XML_TYPE);
                bw.Write((ushort)8);
                bw.Write(8 + bodyLen);
                bw.Write(stringPool);
                if (resMapChunk.Length > 0)
                    bw.Write(resMapChunk);
                foreach (byte[] chunk in _chunks)
                    bw.Write(chunk);
                return ms.ToArray();
            }
        }

        public static byte[] BuildStringPool(IList<string> strings, bool utf8)
        {
            using (MemoryStream dataStream = new MemoryStream())
            using (BinaryWriter dataWriter = new BinaryWriter(dataStream))
            {
                uint[] offsets = new uint[strings.Count];
                for (int i = 0; i < strings.Count; i++)
                {
                    offsets[i] = (uint)dataStream.Position;
                    string s = strings[i] ?? "";
                    if (utf8)
                    {
                        byte[] utf8Bytes = Encoding.UTF8.GetBytes(s);
                        WriteUtf8Length(dataWriter, s.Length);
                        WriteUtf8Length(dataWriter, utf8Bytes.Length);
                        dataWriter.Write(utf8Bytes);
                        dataWriter.Write((byte)0);
                    }
                    else
                    {
                        WriteUtf16Length(dataWriter, s.Length);
                        dataWriter.Write(Encoding.Unicode.GetBytes(s));
                        dataWriter.Write((ushort)0);
                    }
                }

                while (dataStream.Length % 4 != 0)
                    dataWriter.Write((byte)0);

                byte[] stringData = dataStream.ToArray();
                const ushort headerSize = 28;
                uint stringsStart = (uint)(headerSize + strings.Count * 4);
                int chunkSize = (int)stringsStart + stringData.Length;

                using (MemoryStream ms = new MemoryStream())
                using (BinaryWriter bw = new BinaryWriter(ms))
                {
                    bw.Write((ushort)RES_TYPE.RES_STRING_POOL_TYPE);
                    bw.Write(headerSize);
                    bw.Write(chunkSize);
                    bw.Write((uint)strings.Count);
                    bw.Write((uint)0); // styleCount
                    bw.Write(utf8 ? (1 << 8) : 0);
                    bw.Write(stringsStart);
                    bw.Write((uint)0); // stylesStart
                    foreach (uint off in offsets)
                        bw.Write(off);
                    bw.Write(stringData);
                    return ms.ToArray();
                }
            }
        }

        private static byte[] BuildResMapChunk(IList<uint> resIds)
        {
            if (resIds.Count == 0)
                return new byte[0];

            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((ushort)RES_TYPE.RES_XML_RESOURCE_MAP_TYPE);
                bw.Write((ushort)8);
                bw.Write(8 + resIds.Count * 4);
                foreach (uint id in resIds)
                    bw.Write(id);
                return ms.ToArray();
            }
        }

        private static void WriteUtf8Length(BinaryWriter bw, int len)
        {
            if (len < 0x80)
            {
                bw.Write((byte)len);
            }
            else
            {
                bw.Write((byte)(((len >> 8) & 0x7F) | 0x80));
                bw.Write((byte)(len & 0xFF));
            }
        }

        private static void WriteUtf16Length(BinaryWriter bw, int len)
        {
            if (len < 0x8000)
            {
                bw.Write((ushort)len);
            }
            else
            {
                bw.Write((ushort)(((len >> 16) & 0x7FFF) | 0x8000));
                bw.Write((ushort)(len & 0xFFFF));
            }
        }
    }

    internal sealed class ArscBuilder
    {
        private readonly bool _utf8;
        private readonly List<string> _globalStrings = new List<string>();
        private readonly List<byte[]> _typeChunks = new List<byte[]>();
        private readonly uint _packageId;

        public ArscBuilder(uint packageId = 0x7F, bool utf8 = true)
        {
            _packageId = packageId;
            _utf8 = utf8;
        }

        public uint AddGlobalString(string s)
        {
            int idx = _globalStrings.IndexOf(s);
            if (idx >= 0)
                return (uint)idx;
            _globalStrings.Add(s);
            return (uint)(_globalStrings.Count - 1);
        }

        public void AddRawTypeChunk(byte[] chunk)
        {
            _typeChunks.Add(chunk);
        }

        public void AddTypeChunk(byte typeId, ushort density, params (DATA_TYPE Type, uint Data)?[] entries)
        {
            const int configSize = 48;
            byte[] configBody = new byte[configSize - 4];
            configBody[(int)ResourceConfig.Density] = (byte)(density & 0xFF);
            configBody[(int)ResourceConfig.Density + 1] = (byte)((density >> 8) & 0xFF);

            AddCustomTypeChunk(typeId, (uint)entries.Length, configSize, configBody, entries);
        }

        public void AddCustomTypeChunk(
            byte typeId,
            uint entryCountHeader,
            int configSizeHeader,
            byte[] configBody,
            params (DATA_TYPE Type, uint Data)?[] entries)
        {
            using (MemoryStream entryDataStream = new MemoryStream())
            using (BinaryWriter entryWriter = new BinaryWriter(entryDataStream))
            {
                uint[] offsets = new uint[entries.Length];
                for (int i = 0; i < entries.Length; i++)
                {
                    if (!entries[i].HasValue)
                    {
                        offsets[i] = 0xFFFFFFFFu;
                        continue;
                    }
                    offsets[i] = (uint)entryDataStream.Position;
                    entryWriter.Write((ushort)8); // entrySize
                    entryWriter.Write((ushort)0); // entryFlags (simple)
                    entryWriter.Write((uint)i);   // key
                    entryWriter.Write((ushort)8); // Res_value.size
                    entryWriter.Write((byte)0);   // Res_value.res0
                    entryWriter.Write((byte)entries[i].Value.Type);
                    entryWriter.Write(entries[i].Value.Data);
                }

                byte[] entryData = entryDataStream.ToArray();
                ushort headerSize = (ushort)(20 + 4 + configBody.Length);
                uint entryStart = (uint)(headerSize + offsets.Length * 4);
                int chunkSize = (int)entryStart + entryData.Length;

                using (MemoryStream ms = new MemoryStream())
                using (BinaryWriter bw = new BinaryWriter(ms))
                {
                    bw.Write((ushort)RES_TYPE.RES_TABLE_TYPE_TYPE);
                    bw.Write(headerSize);
                    bw.Write(chunkSize);
                    bw.Write(typeId);
                    bw.Write((byte)0);
                    bw.Write((ushort)0);
                    bw.Write(entryCountHeader);
                    bw.Write(entryStart);
                    bw.Write(configSizeHeader);
                    bw.Write(configBody);
                    foreach (uint off in offsets)
                        bw.Write(off);
                    bw.Write(entryData);
                    _typeChunks.Add(ms.ToArray());
                }
            }
        }

        public byte[] Build()
        {
            byte[] globalPool = BinaryXmlBuilder.BuildStringPool(_globalStrings, _utf8);
            byte[] typeStrings = BinaryXmlBuilder.BuildStringPool(new[] { "string", "drawable" }, _utf8);
            byte[] keyStrings = BinaryXmlBuilder.BuildStringPool(new[] { "entry0", "entry1" }, _utf8);

            int typeChunksSize = 0;
            foreach (byte[] tc in _typeChunks)
                typeChunksSize += tc.Length;

            const ushort pkgHeaderSize = 288;
            int pkgChunkSize = pkgHeaderSize + typeStrings.Length + keyStrings.Length + typeChunksSize;
            int totalSize = 12 + globalPool.Length + pkgChunkSize;

            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                // RES_TABLE_TYPE header (12 bytes)
                bw.Write((ushort)RES_TYPE.RES_TABLE_TYPE);
                bw.Write((ushort)12);
                bw.Write(totalSize);
                bw.Write(1); // packageCount

                // Global StringPool
                bw.Write(globalPool);

                // RES_TABLE_PACKAGE_TYPE header (288 bytes)
                bw.Write((ushort)RES_TYPE.RES_TABLE_PACKAGE_TYPE);
                bw.Write(pkgHeaderSize);
                bw.Write(pkgChunkSize);
                bw.Write(_packageId);
                bw.Write(new byte[pkgHeaderSize - 12]); // package name + offsets padding

                // TypeString & KeyString pools
                bw.Write(typeStrings);
                bw.Write(keyStrings);

                // Type chunks
                foreach (byte[] tc in _typeChunks)
                    bw.Write(tc);

                return ms.ToArray();
            }
        }
    }
}
