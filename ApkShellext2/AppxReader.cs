using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Drawing;
using System.Text.RegularExpressions;

namespace ApkShellext2 {
    /// <summary>
    /// 
    /// </summary>
    public class AppxReader : AppPackageReader {
        private const string AppxManifestXml = @"AppxManifest.xml";
        //private const string elemPackage = @"Package";
        private const string elemIdentity = @"Identity";
        private const string elemProperties = @"Properties";
        private const string elemDisplayName = @"DisplayName";
        private const string elemLogo = @"Logo";
        private const string elemPhoneIdentity = @"mp:PhoneIdentity";

        private const string attrVersion = @"Version";
        private const string attrName = @"Name";
        private const string attrPublisher = @"Publisher";
        private const string attrPhoneProductID = @"PhoneProductId";

        private ZipArchive zip;
        private string iconPath = "";

        private string version = "";
        private string appname = "";
        private string packageName = "";
        private string publisher = "";
        private string productid = "";

        public AppxReader(Stream stream) {
            FileName = "";
            try {
                zip = OpenZipArchive(stream, true);
                Extract();
            } catch {
                Dispose();
                throw;
            }
        }

        public AppxReader(string path) {
            FileName = path;
            FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try {
                zip = OpenZipArchive(fs, false);
                Extract();
            } catch {
                Dispose();
                fs.Dispose();
                throw;
            }
        }

        public void Extract() {
            ZipArchiveEntry en = FindZipEntry(zip, AppxManifestXml);
            if (en == null)
                throw new EntryPointNotFoundException("cannot find " + AppxManifestXml);

            byte[] xmlbytes = ReadZipEntryBytes(en, MaxManifestBytes);

            XmlDocument xml = new XmlDocument();
            xml.XmlResolver = null;
            XmlReaderSettings settings = new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 10 * 1024 * 1024
            };
            using (MemoryStream ms = new MemoryStream(xmlbytes))
            using (XmlReader reader = XmlReader.Create(ms, settings)) {
                xml.Load(reader);
            }

            XmlElement packageNode = xml.DocumentElement;
            if (packageNode == null)
                return;

            XmlElement Identity = packageNode[elemIdentity];
            if (Identity != null) {
                version = Identity.GetAttribute(attrVersion) ?? "";
                packageName = Identity.GetAttribute(attrName) ?? "";
                publisher = Identity.GetAttribute(attrPublisher) ?? "";
                try {
                    Match m = Regex.Match(publisher, @"CN=([^,]*),?", RegexOptions.None, TimeSpan.FromMilliseconds(200));
                    if (m.Success) {
                        publisher = m.Groups[1].Value;
                    }
                } catch (RegexMatchTimeoutException) {
                }
            }

            XmlElement properties = packageNode[elemProperties];
            if (properties != null) {
                XmlElement DisplayName = properties[elemDisplayName];
                if (DisplayName != null) {
                    appname = DisplayName.InnerText ?? "";
                }
                XmlElement Logo = properties[elemLogo];
                if (Logo != null) {
                    iconPath = (Logo.InnerText ?? "").Replace(@"\", @"/");
                }
            }

            XmlElement PhoneIdentity = packageNode[elemPhoneIdentity];
            if (PhoneIdentity != null && PhoneIdentity.Attributes[attrPhoneProductID] != null) {
                productid = PhoneIdentity.Attributes[attrPhoneProductID].Value;
            } else {
                productid = "";
            }
        }

        public override AppPackageReader.AppType Type {
            get {
                return AppType.WindowsPhoneApp;
            }
        }

        public override string AppName {
            get {
                return appname;
            }
        }

        public override string Version {
            get {
                return version;
            }
        }

        public override string Publisher {
            get {
                return publisher;
            }
        }

        public override string PackageName {
            get {
                return packageName;
            }
        }

        public override string AppID {
            get {
                return productid;
            }
        }

        public override Bitmap Icon {
            get {
                if (string.IsNullOrEmpty(iconPath))
                    throw new Exception("Cannot find logo path");
                int dot = iconPath.LastIndexOf('.');
                if (dot <= 0 || dot >= iconPath.Length - 1)
                    throw new Exception("Invalid logo path: " + iconPath);
                string name = iconPath.Substring(0, dot);
                string extension = iconPath.Substring(dot + 1);
                Regex logoRegex = new Regex(
                    Regex.Escape(name) + @"(\.scale\-(\d+))?" + @"\." + Regex.Escape(extension) + "$",
                    RegexOptions.IgnoreCase,
                    TimeSpan.FromMilliseconds(200));
                ZipArchiveEntry logo = null;
                int scale = -1;
                foreach (ZipArchiveEntry en in zip.Entries) {
                    Match m;
                    try {
                        m = logoRegex.Match(en.FullName.Replace('\\', '/'));
                    } catch (RegexMatchTimeoutException) {
                        continue;
                    }
                    if (m.Success) {
                        if (m.Groups[1].Value == "") { // exactly matching, no scale
                            logo = en;
                            break;
                        } else { // find the biggest scale
                            int newScale;
                            if (int.TryParse(m.Groups[2].Value, out newScale) && newScale > scale) {
                                logo = en;
                                scale = newScale;
                            }
                        }
                    }
                }
                if (logo != null) {
                    byte[] imageBytes = ReadZipEntryBytes(logo, MaxImageBytes);
                    using (MemoryStream ms = new MemoryStream(imageBytes)) {
                        return LoadDetachedBitmap(ms);
                    }
                } else {
                    throw new EntryPointNotFoundException("Cannot find Logo file: " + iconPath);
                }
            }
        }

        private bool disposed = false;
        protected override void Dispose(bool disposing) {
            if (disposed) return;
            if (disposing) {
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
