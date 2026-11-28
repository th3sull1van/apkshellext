using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO.Compression;
using System.Xml;
using System.IO;
using System.Drawing;

namespace ApkShellext2 {
    /// <summary>
    /// Read AppxBundle
    /// </summary>
    public class AppxBundleReader :AppPackageReader {
        private ZipArchive zip;
        private MemoryStream appxStream;
        private AppxReader appxReader= null;

        private const string AppxBundleManifestXml = @"AppxMetadata/AppxBundleManifest.xml";
        //private const string ElemIdentity = @"Identity";
        //private const string ElemProperties = @"Properties";
        //private const string ElemDisplayName = @"DisplayName";
        private const string ElemPackage = @"Package";
        //private const string AttrVersion = @"Version";
        //private const string AttrName = @"Name";
        //private const string AttrPublisher = @"Publisher";
        private const string AttrType = @"Type";
        private const string ValApplication = @"application";
        private const string AttrFileName = @"FileName";

        public AppxBundleReader(Stream stream) {
            FileName = "";
            try {
                openFile(stream, true);
            } catch {
                Dispose();
                throw;
            }
        }

        public AppxBundleReader(string path) {
            FileName = path;
            FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try {
                openFile(fs, false);
            } catch {
                Dispose();
                fs.Dispose();
                throw;
            }
        }

        private void openFile(Stream stream, bool leaveOpen) {
            string appxFileName = "";
            zip = OpenZipArchive(stream, leaveOpen);
            ZipArchiveEntry en = FindZipEntry(zip, AppxBundleManifestXml);
            if (en == null)
                throw new EntryPointNotFoundException("cannot find " + AppxBundleManifestXml);

            byte[] manifestBytes = ReadZipEntryBytes(en, MaxManifestBytes);
            XmlReaderSettings settings = new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 10 * 1024 * 1024
            };
            using (MemoryStream ms = new MemoryStream(manifestBytes))
            using (XmlReader reader = XmlReader.Create(ms, settings)) {
                while (reader.ReadToFollowing(ElemPackage)) {
                    if (reader.GetAttribute(AttrType) == ValApplication) {
                        appxFileName = reader.GetAttribute(AttrFileName);
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(appxFileName))
                throw new Exception("Cannot find application in " + AppxBundleManifestXml);

            en = FindZipEntry(zip, appxFileName);
            if (en == null)
                throw new EntryPointNotFoundException("cannot find appx " + appxFileName);

            byte[] appxBytes = ReadZipEntryBytes(en, MaxNestedPackageBytes);
            appxStream = new MemoryStream(appxBytes);
            appxReader = new AppxReader(appxStream);
        }

        public override AppPackageReader.AppType Type {
            get {
                return AppType.WindowsPhoneAppBundle;
            }
        }

        public override Bitmap Icon {
            get {
                return appxReader != null ? appxReader.Icon : null;
            }
        }

        public override string AppName {
            get {
                return appxReader != null ? appxReader.AppName : "";
            }
        }

        public override string PackageName {
            get {
                return appxReader != null ? appxReader.PackageName : "";
            }
        }

        public override string Version {
            get {
                return appxReader != null ? appxReader.Version : "";
            }
        }

        public override string Publisher {
            get {
                return appxReader != null ? appxReader.Publisher : "";
            }
        }

        public override string AppID {
            get {
                return appxReader != null ? appxReader.AppID : "";
            }
        }
        private bool disposed = false;
        protected override void Dispose(bool disposing) {
            if (disposed) return;
            if (disposing) {
                if (appxReader != null) {
                    appxReader.Close();
                    appxReader = null;
                }
                if (appxStream != null) {
                    appxStream.Dispose();
                    appxStream = null;
                }
                if (zip != null) {
                    zip.Dispose();
                    zip = null;
                }
            }
            disposed = true;
            base.Dispose(disposing);
        }

        public void Close() {
            Dispose();
        }
    }
}
