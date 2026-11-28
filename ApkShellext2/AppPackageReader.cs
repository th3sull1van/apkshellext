using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Drawing;
using System.Globalization;
using ApkQuickReader;
using System.IO;
using System.IO.Compression;

namespace ApkShellext2 {
    /// <summary>
    /// This is the base class for package reader
    /// defines common method a package reader should have
    /// for reusing and simplify in the code
    /// </summary>
    public class AppPackageReader : IDisposable{
        public const string extAPK = ".apk";
        public const string extIPA = ".ipa";
        public const string extAPPX = ".appx";
        public const string extAPPXBUNDLE = ".appxbundle";

        internal const int MaxManifestBytes = 32 * 1024 * 1024;
        internal const int MaxImageBytes = 16 * 1024 * 1024;
        internal const int MaxNestedPackageBytes = 64 * 1024 * 1024;

        public enum AppType {
            AndroidApp,
            iOSApp,
            WindowsPhoneAppBundle,
            WindowsPhoneApp
        }
        private Dictionary<string, object> Flags;

        public virtual string FileName { get; protected set; }
        // App name 
        public virtual string AppName { get { return ""; } }
        // Package Name
        public virtual string PackageName { get { return ""; } }

        // App version
        public virtual string Version { get { return ""; } }
        // Sub version
        public virtual string Revision { get { return ""; } }

        public virtual CultureInfo Culture { get; set; }

        // Publisher
        public virtual string Publisher { get { return ""; } }

        public virtual Bitmap Icon { get { return null; } }

        public virtual string AppID { get { return ""; } }

        public virtual AppType Type { get { return AppType.AndroidApp; } }

        // use for other information, or file type specific info
        public virtual void setFlag(string flag, object value) {
            if (Flags == null)
                Flags = new Dictionary<string, object>();
            Flags[flag] = value;
        }

        public virtual object getFlag(string flag) {
            if (Flags != null && Flags.ContainsKey(flag))
                return Flags[flag];
            else
                return null;
        }

        public virtual Bitmap getIcon(Size size) {
            using (Bitmap icon = Icon) {
                return Utility.ResizeBitmap(icon, size);
            }
        }

        // Public implementation of Dispose pattern callable by consumers. 
        public void Dispose() {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        bool disposed;
        // Protected implementation of Dispose pattern. 
        protected virtual void Dispose(bool disposing) {
            if (disposed)
                return;
            if (Flags != null)
                Flags.Clear();
            Flags = null;
            disposed = true;
        }

        internal static ZipArchive OpenZipArchive(Stream stream, bool leaveOpen) {
            if (stream == null)
                throw new ArgumentNullException("stream");
            if (stream.CanSeek) {
                return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen);
            }
            MemoryStream ms = new MemoryStream();
            try {
                byte[] buffer = new byte[8192];
                int totalRead = 0;
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) {
                    totalRead += read;
                    if (totalRead > MaxNestedPackageBytes)
                        throw new InvalidDataException("Stream exceeds maximum allowed size.");
                    ms.Write(buffer, 0, read);
                }
                ms.Position = 0;
                return new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
            } catch {
                ms.Dispose();
                throw;
            }
        }

        internal static ZipArchiveEntry FindZipEntry(ZipArchive zip, string path) {
            if (zip == null || string.IsNullOrEmpty(path))
                return null;
            string normalized = path.Replace('\\', '/').TrimStart('/');
            ZipArchiveEntry exact = zip.GetEntry(normalized);
            if (exact != null)
                return exact;
            foreach (ZipArchiveEntry entry in zip.Entries) {
                string entryName = entry.FullName.Replace('\\', '/').TrimStart('/');
                if (string.Equals(entryName, normalized, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }
            return null;
        }

        internal static byte[] ReadZipEntryBytes(ZipArchiveEntry entry, int maxBytes) {
            if (entry == null)
                throw new EntryPointNotFoundException("ZIP entry not found.");
            if (maxBytes <= 0)
                throw new ArgumentOutOfRangeException("maxBytes");
            if (entry.Length > maxBytes)
                throw new InvalidDataException("ZIP entry exceeds maximum allowed size.");

            using (Stream s = entry.Open())
            using (MemoryStream ms = new MemoryStream()) {
                byte[] buffer = new byte[8192];
                int totalRead = 0;
                int read;
                while ((read = s.Read(buffer, 0, buffer.Length)) > 0) {
                    totalRead += read;
                    if (totalRead > maxBytes)
                        throw new InvalidDataException("ZIP entry exceeds maximum allowed size.");
                    ms.Write(buffer, 0, read);
                }
                return ms.ToArray();
            }
        }

        internal static Bitmap LoadDetachedBitmap(Stream stream) {
            if (stream == null)
                return null;
            using (Bitmap tmp = new Bitmap(stream)) {
                return new Bitmap(tmp);
            }
        }

        public static AppType getAppType(string path) {
            string suffix = Path.GetExtension(path);
            if (string.Equals(suffix, extAPK, StringComparison.OrdinalIgnoreCase)) {
                return AppType.AndroidApp;
            } else if (string.Equals(suffix, extIPA, StringComparison.OrdinalIgnoreCase)) {
                return AppType.iOSApp;
            } else if (string.Equals(suffix, extAPPXBUNDLE, StringComparison.OrdinalIgnoreCase)) {
                return AppType.WindowsPhoneAppBundle;
            } else if (string.Equals(suffix, extAPPX, StringComparison.OrdinalIgnoreCase)) {
                return AppType.WindowsPhoneApp;
            } else {
                throw new NotSupportedException(suffix + " type is not supported.");
            }
        }

        public static AppPackageReader Read(string path) {
            switch (getAppType(path)) {
                case AppType.AndroidApp:
                    return new ApkReader(path);
                case AppType.iOSApp:
                    return new IpaReader(path);
                case AppType.WindowsPhoneAppBundle:
                    return new AppxBundleReader(path);
                case AppType.WindowsPhoneApp:
                    return new AppxReader(path);
                default :
                    throw new NotSupportedException("File type is not supported.");
            }
        }

        protected void Log(string message) {
            Utility.Log(this, Path.GetFileName(FileName), message);
        }
    }
}
