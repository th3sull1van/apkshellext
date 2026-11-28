using PlistCS;
using PNGDecrush;
using SharpShell.Attributes;
using SharpShell.Extensions;
using SharpShell.Diagnostics;
using SharpShell.Exceptions;
using SharpShell.ServerRegistration;
using SharpShell.SharpIconHandler;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.IO.Compression;
using Microsoft.Win32;
using System.Text.RegularExpressions;
using Ionic.Zlib;

namespace ApkShellext2
{
    public class IpaReader : AppPackageReader
    {
        private string strAppRoot;
        private Dictionary<string, object> infoPlistDic;
        private Dictionary<string, object> itunesMetadataDic;
        private bool itunesMetadataLoaded = false;
        private ZipArchive zip;

        private const string iTunesMetadataPath = @"iTunesMetadata.plist";
        private const string infoPlistPath = @"(Payload/.*\.app/)Info\.plist";
        private const string CFBundleIcons = @"CFBundleIcons";
        private const string CFBundleIconsIpad = @"CFBundleIcons~ipad";
        private const string CFBundlePrimaryIcon = @"CFBundlePrimaryIcon";
        private const string CFBundleIconFile = @"CFBundleIconFile";
        private const string CFBundleIconFiles = @"CFBundleIconFiles";
        private const string CFBundleDisplayName = @"CFBundleDisplayName";
        private const string FacebookDisplayName = @"FacebookDisplayName";
        private const string CFBundleIdentifier = @"CFBundleIdentifier";
        private const string CFBundleShortVersionString = @"CFBundleShortVersionString";
        private const string CFBundleVersion = @"CFBundleVersion";
        private const string CFBundleResourceSpecification = @"CFBundleResourceSpecification";

        public const string flagAppId = @"itemId";
        public const string flagCopyright = @"copyright";

        public IpaReader(string path) {
            FileName = path;
            FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try {
                openStream(fs, false);
            } catch {
                Dispose();
                fs.Dispose();
                throw;
            }
        }

        public IpaReader(Stream stream) {
            try {
                openStream(stream, true);
            } catch {
                Dispose();
                throw;
            }
        }

        private void openStream(Stream stream, bool leaveOpen) {
            zip = OpenZipArchive(stream, leaveOpen);
            ZipArchiveEntry infoPlist = null;
            Regex infoPlistRegex = new Regex(infoPlistPath, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200));
            foreach (ZipArchiveEntry en in zip.Entries) {
                Match m;
                try {
                    m = infoPlistRegex.Match(en.FullName.Replace('\\', '/'));
                } catch (RegexMatchTimeoutException) {
                    continue;
                }
                if (m.Success) {
                    strAppRoot = m.Groups[1].Value;
                    infoPlist = en;
                    break;
                }
            }

            if (infoPlist == null) {
                throw new EntryPointNotFoundException("cannot find info.plist");
            }

            byte[] infoBytes = ReadZipEntryBytes(infoPlist, MaxManifestBytes);
            infoPlistDic = Plist.readPlist(infoBytes) as Dictionary<string, object>;
            if (infoPlistDic == null) {
                infoPlistDic = new Dictionary<string, object>();
            }
        }

        private Dictionary<string, object> getItunesMetadata() {
            if (!itunesMetadataLoaded) {
                itunesMetadataLoaded = true;
                try {
                    ZipArchiveEntry itunesMetadata = FindZipEntry(zip, iTunesMetadataPath);
                    if (itunesMetadata != null) {
                        byte[] itunesMetadataBytes = ReadZipEntryBytes(itunesMetadata, MaxManifestBytes);
                        itunesMetadataDic = Plist.readPlist(itunesMetadataBytes) as Dictionary<string, object>;
                    }
                } catch {
                    itunesMetadataDic = null;
                }
            }
            return itunesMetadataDic;
        }

        public string[] getStrings(Dictionary<string, object> dic, string[] keys) {
            if (dic == null || keys == null || keys.Length == 0) {
                return new string[0];
            }
            for (int i = 0; i < keys.Length - 1; i++) {
                object next;
                if (dic.TryGetValue(keys[i], out next)) {
                    dic = next as Dictionary<string, object>;
                    if (dic == null) {
                        return new string[0];
                    }
                } else {
                    return new string[0];
                }
            }
            object val;
            if (!dic.TryGetValue(keys[keys.Length - 1], out val) || val == null) {
                return new string[0];
            }

            string strVal = val as string;
            if (strVal != null) {
                return new string[] { strVal };
            }

            List<object> listVal = val as List<object>;
            if (listVal != null) {
                List<string> results = new List<string>(listVal.Count);
                foreach (object item in listVal) {
                    if (item != null) {
                        results.Add(item.ToString());
                    }
                }
                return results.ToArray();
            }

            if (val is Dictionary<string, object> || val is byte[]) {
                return new string[0];
            }

            if (val is IFormattable) {
                return new string[] { ((IFormattable)val).ToString(null, System.Globalization.CultureInfo.InvariantCulture) };
            }

            return new string[] { val.ToString() };
        }

        private Bitmap decodeZipEntryImage(ZipArchiveEntry image) {
            if (image == null) {
                return null;
            }
            byte[] imageBytes = ReadZipEntryBytes(image, MaxImageBytes);
            try {
                using (MemoryStream imageIn = new MemoryStream(imageBytes))
                using (MemoryStream imageOut = new MemoryStream()) {
                    PNGDecrusher.Decrush(imageIn, imageOut);
                    imageOut.Position = 0;
                    return LoadDetachedBitmap(imageOut);
                }
            } catch (InvalidDataException) { // image is not crushed
                using (MemoryStream imageIn = new MemoryStream(imageBytes)) {
                    return LoadDetachedBitmap(imageIn);
                }
            }
        }

        private void addUniqueEntry(ZipArchiveEntry entry, HashSet<string> seenPaths, List<ZipArchiveEntry> results) {
            if (entry == null) {
                return;
            }
            string key = entry.FullName.Replace('\\', '/');
            if (seenPaths.Add(key)) {
                results.Add(entry);
            }
        }

        private void collectMatchingEntries(string name, HashSet<string> seenPaths, List<ZipArchiveEntry> results) {
            if (string.IsNullOrEmpty(name)) {
                return;
            }
            string cleanName = name.Replace('\\', '/').TrimStart('/');
            if (cleanName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
                addUniqueEntry(FindZipEntry(zip, strAppRoot + cleanName), seenPaths, results);
                string stem = cleanName.Substring(0, cleanName.Length - 4);
                string[] suffixes = new string[] { "@3x.png", "@2x.png", "@3x~ipad.png", "@2x~ipad.png", "~ipad.png" };
                foreach (string suffix in suffixes) {
                    addUniqueEntry(FindZipEntry(zip, strAppRoot + stem + suffix), seenPaths, results);
                }
            } else {
                string[] suffixes = new string[] { "@3x.png", "@2x.png", "@3x~ipad.png", "@2x~ipad.png", "~ipad.png", ".png", "" };
                foreach (string suffix in suffixes) {
                    addUniqueEntry(FindZipEntry(zip, strAppRoot + cleanName + suffix), seenPaths, results);
                }
            }
        }

        public Bitmap getImage(string[] keys) {
            string[] images = getStrings(infoPlistDic, keys);
            if (images.Length > 0) {
                return getImage(images[0]);
            }
            return null;
        }

        public Bitmap getImage(string name) {
            if (string.IsNullOrEmpty(name)) {
                return null;
            }
            ZipArchiveEntry image;
            if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
                image = FindZipEntry(zip, strAppRoot + name + @"@3x.png")
                     ?? FindZipEntry(zip, strAppRoot + name + @"@2x.png")
                     ?? FindZipEntry(zip, strAppRoot + name + @"@2x~ipad.png")
                     ?? FindZipEntry(zip, strAppRoot + name + @"~ipad.png")
                     ?? FindZipEntry(zip, strAppRoot + name + ".png");
            } else {
                image = FindZipEntry(zip, strAppRoot + name);
            }
            return decodeZipEntryImage(image);
        }

        public override AppPackageReader.AppType Type {
            get {
                return AppType.iOSApp;
            }
        }

        public override string AppName {
            get {
                try {
                    string[] n = getStrings(infoPlistDic, new string[] {
                    CFBundleDisplayName});
                    if (n.Count() == 0) {
                        n = getStrings(infoPlistDic, new string[] {
                        FacebookDisplayName });
                    }
                    return n[0];
                } catch {
                    return "";
                }
            }
        }

        public override string Version {
            get {
                try {
                    return getStrings(infoPlistDic, new string[] {
                    CFBundleShortVersionString})[0];
                } catch {
                    return "";
                }
            }
        }

        public override string Revision {
            get {
                try {
                    return getStrings(infoPlistDic, new string[] {
                    CFBundleVersion})[0];
                } catch {
                    return "";
                }
            }
        }

        public override string PackageName {
            get {
                try {
                    return getStrings(infoPlistDic, new string[] {
                    CFBundleIdentifier})[0];
                } catch {
                    return "";
                }
            }
        }
        public override Bitmap Icon {
            get {
                try {
                    HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    List<ZipArchiveEntry> candidateEntries = new List<ZipArchiveEntry>();

                    string[][] plistKeyPaths = new string[][] {
                        new string[] { CFBundleIcons, CFBundlePrimaryIcon, CFBundleIconFiles },
                        new string[] { CFBundleIcons, CFBundlePrimaryIcon, CFBundleIconFile },
                        new string[] { CFBundleIconsIpad, CFBundlePrimaryIcon, CFBundleIconFiles },
                        new string[] { CFBundleIconsIpad, CFBundlePrimaryIcon, CFBundleIconFile },
                        new string[] { CFBundleIconFiles },
                        new string[] { CFBundleIconFile }
                    };

                    foreach (string[] keyPath in plistKeyPaths) {
                        string[] names = getStrings(infoPlistDic, keyPath);
                        foreach (string name in names) {
                            collectMatchingEntries(name, seenPaths, candidateEntries);
                        }
                    }

                    collectMatchingEntries("AppIcon", seenPaths, candidateEntries);
                    collectMatchingEntries("Icon", seenPaths, candidateEntries);

                    // Fallback scan of top-level PNG entries directly under strAppRoot starting with AppIcon or Icon
                    if (!string.IsNullOrEmpty(strAppRoot)) {
                        string normalizedRoot = strAppRoot.Replace('\\', '/');
                        foreach (ZipArchiveEntry entry in zip.Entries) {
                            string fullName = entry.FullName.Replace('\\', '/');
                            if (!fullName.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)) {
                                continue;
                            }
                            string rel = fullName.Substring(normalizedRoot.Length);
                            if (rel.IndexOf('/') >= 0 || !rel.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
                                continue;
                            }
                            if (rel.StartsWith("AppIcon", StringComparison.OrdinalIgnoreCase) ||
                                rel.StartsWith("Icon", StringComparison.OrdinalIgnoreCase)) {
                                addUniqueEntry(entry, seenPaths, candidateEntries);
                            }
                        }
                    }

                    Bitmap bestIcon = null;
                    long bestArea = -1;
                    long bestLength = -1;
                    foreach (ZipArchiveEntry entry in candidateEntries) {
                        Bitmap decoded = null;
                        try {
                            decoded = decodeZipEntryImage(entry);
                        } catch {
                            decoded = null;
                        }
                        if (decoded == null) {
                            continue;
                        }
                        long area = (long)decoded.Width * decoded.Height;
                        long len = entry.Length;
                        if (area > bestArea || (area == bestArea && len > bestLength)) {
                            if (bestIcon != null) {
                                bestIcon.Dispose();
                            }
                            bestIcon = decoded;
                            bestArea = area;
                            bestLength = len;
                        } else {
                            decoded.Dispose();
                        }
                    }
                    return bestIcon;
                } catch {
                    return null;
                }
            }
        }

        public override string Publisher {
            get {
                try {
                    Dictionary<string, object> meta = getItunesMetadata();
                    if (meta == null)
                        return "";
                    string[] vals = getStrings(meta, new string[] { flagCopyright });
                    return vals.Length > 0 ? vals[0] : "";
                } catch {
                    return "";
                }
            }
        }

        public override string AppID {
            get {
                try {
                    Dictionary<string, object> meta = getItunesMetadata();
                    if (meta == null)
                        return "";
                    string[] vals = getStrings(meta, new string[] { flagAppId });
                    return vals.Length > 0 ? vals[0] : "";
                } catch {
                    return "";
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
