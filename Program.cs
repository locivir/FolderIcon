using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.IconLib;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Locivir
{
    class FolderIcon
    {
        private const UInt32 FCSM_ICONFILE = 0x00000010;
        private const UInt32 FCS_READ = 0x00000001;
        private const UInt32 FCS_FORCEWRITE = 0x00000002;
        private const UInt32 FCS_WRITE = FCS_READ | FCS_FORCEWRITE;

        // Exit codes (documented in PrintUsage and README.md)
        private const int EXIT_OK = 0;          // success (also: /? help)
        private const int EXIT_USAGE = 1;       // bad or missing arguments
        private const int EXIT_INPUT = 2;       // input file / directory missing or unreadable
        private const int EXIT_ICON = 3;        // icon creation failed
        private const int EXIT_FOLDER = 4;      // setting the folder icon / desktop.ini / clear failed
        private const int EXIT_UNEXPECTED = 5;  // any other unexpected error

        private static readonly int[] IconSizes = { 256, 128, 96, 64, 48, 32, 24, 16 };

        private static bool icononly = false;
        private static bool clear = false;
        private static bool full = false;
        private static bool hidden = false;
        private static bool noPng = false;  // /nopng: store the 256 layer as BMP too (legacy format)
        private static int sharpen = 0;     // /sharpen[:<percent>]: 0 = off (output identical to 2.1.0.0)
        private const int SharpenDefault = 200;
        private const int SharpenMax = 1000;
        private const int SharpenMaxLayer = 48;    // only the 16, 24, 32 and 48 px layers are sharpened
        private const double SharpenSigma = 0.7;   // Gaussian radius in pixels of the layer itself
        private static bool folderTypeSet = false;
        private static string folderType = FolderType.Pictures.ToString(); // null = do not write FolderType

        static int Main(string[] args)
        {
            // Never show Windows error boxes (critical-error, GP-fault, open-file): this exe runs unattended in batches.
            SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
            ConnectConsole();
            try
            {
                return Run(args);
            }
            catch (Exception e)
            {
                return Fail(EXIT_UNEXPECTED, "Unexpected error: " + e.Message);
            }
        }

        private static int Run(string[] args)
        {
            if (args == null || args.Length == 0 || string.IsNullOrWhiteSpace(args[0]))
                return Usage(null);

            string target = null;
            foreach (string arg in args)
            {
                if (arg.StartsWith("/"))
                {
                    string sw = arg.ToLowerInvariant();
                    if (sw == "/?")
                    {
                        PrintUsage();
                        return EXIT_OK;
                    }
                    else if (sw == "/clear") clear = true;
                    else if (sw == "/icononly") icononly = true;
                    else if (sw == "/full") full = true;
                    else if (sw == "/hidden") hidden = true;
                    else if (sw == "/nopng") noPng = true;
                    else if (sw == "/sharpen") sharpen = SharpenDefault;
                    else if (sw.StartsWith("/sharpen:"))
                    {
                        string value = arg.Substring("/sharpen:".Length);
                        if (!int.TryParse(value, out sharpen) || sharpen < 1 || sharpen > SharpenMax)
                            return Usage("Sharpen amount must be a whole number from 1 to " + SharpenMax + ": " + value);
                    }
                    else if (sw.StartsWith("/foldertype:"))
                    {
                        string value = arg.Substring("/foldertype:".Length);
                        if (!ParseFolderType(value, out folderType))
                            return Usage("Unknown folder type: " + value);
                        folderTypeSet = true;
                    }
                    else
                        return Usage("Unknown switch: " + arg);
                }
                else if (target == null)
                    target = arg;
                else
                    return Usage("More than one file or directory supplied.");
            }

            if (string.IsNullOrWhiteSpace(target))
                return Usage("No file or directory supplied.");
            if (clear && (icononly || hidden || noPng || sharpen > 0 || folderTypeSet))
                return Usage("/clear cannot be combined with /icononly, /hidden, /nopng, /sharpen or /foldertype.");
            if (full && !clear)
                return Usage("/full is only valid with /clear.");
            if (icononly && folderTypeSet)
                return Usage("/foldertype is not valid with /icononly.");

            return clear ? ClearFolderIcon(target) : SetIcon(target);
        }

        private static bool ParseFolderType(string value, out string result)
        {
            result = null;
            if (string.Equals(value, "none", StringComparison.OrdinalIgnoreCase))
                return true;
            foreach (string name in Enum.GetNames(typeof(FolderType)))
            {
                if (string.Equals(name, value, StringComparison.OrdinalIgnoreCase))
                {
                    result = name;
                    return true;
                }
            }
            return false;
        }

        private static void PrintUsage()
        {
            AttachConsole(-1);
            // Only wait for [Enter] when a person is at a console; redirected / batch callers must never block.
            bool interactive = !Console.IsInputRedirected && !Console.IsOutputRedirected;
            Console.WriteLine("");
            Console.WriteLine($"Usage: {typeof(FolderIcon)} [/foldertype:<type>|none] [/hidden] [/nopng] [/sharpen[:<amount>]] \"<filename>\"");
            Console.WriteLine("       Set supplied image as folder icon for the folder it's in.");
            Console.WriteLine("       Writes <name>.ico next to the image (an existing <name>.ico is overwritten).");
            Console.WriteLine("       /foldertype  Explorer folder type written to desktop.ini: Pictures (default),");
            Console.WriteLine("                    Documents, Music, Videos, Generic; 'none' leaves it untouched.");
            Console.WriteLine("       /hidden      Mark the generated .ico file Hidden.");
            Console.WriteLine("       /nopng       Store the 256 px layer as BMP instead of PNG (larger file, ~410 KB).");
            Console.WriteLine("       /sharpen     Sharpen the 16, 24, 32 and 48 px layers. Amount in percent, 1-1000,");
            Console.WriteLine("                    default 200. Only fully opaque interior pixels change; alpha and the");
            Console.WriteLine("                    anti-aliased edge are untouched. Larger layers are unchanged.");
            Console.WriteLine($"Usage: {typeof(FolderIcon)} /icononly [/hidden] [/nopng] [/sharpen[:<amount>]] \"<filename>\"");
            Console.WriteLine("       Only create the icon.");
            Console.WriteLine($"Usage: {typeof(FolderIcon)} /clear [/full] \"<directory>\"");
            Console.WriteLine("       Reset supplied folder to not use an icon.");
            Console.WriteLine("       /full        Also delete the .ico named in desktop.ini (only if it is in that folder),");
            Console.WriteLine("                    remove FolderIcon's desktop.ini keys, delete desktop.ini when no other");
            Console.WriteLine("                    keys remain and then remove the folder's ReadOnly attribute.");
            Console.WriteLine($"Usage: {typeof(FolderIcon)} /?");
            Console.WriteLine("");
            Console.WriteLine("Exit codes: 0 ok, 1 usage, 2 input missing/unreadable, 3 icon creation failed,");
            Console.WriteLine("            4 folder icon / desktop.ini / clear failed, 5 unexpected error.");
            Console.WriteLine("            Error messages go to stderr.");
            if (interactive)
            {
                Console.WriteLine("");
                Console.WriteLine("Press [Enter] to return...");
            }
            FreeConsole();
            if (interactive)
                Console.ReadLine();
        }

        private static int Usage(string message)
        {
            if (message != null)
                Console.Error.WriteLine("FolderIcon: " + message);
            PrintUsage();
            return EXIT_USAGE;
        }

        private static int Fail(int code, string message)
        {
            try { Console.Error.WriteLine("FolderIcon: " + message); } catch { }
            return code;
        }

        private static int SetIcon(string target)
        {
            string filename;
            try
            {
                // Get the full path of the file
                filename = Path.GetFullPath(target);
            }
            catch (Exception e)
            {
                return Fail(EXIT_INPUT, "Invalid path '" + target + "': " + e.Message);
            }

            if (!File.Exists(filename))
                return Fail(EXIT_INPUT, "File not found: " + filename);

            string iconFile = filename;
            if (!string.Equals(Path.GetExtension(filename), ".ico", StringComparison.OrdinalIgnoreCase))
            {
                int rc = CreateIcon(filename, out iconFile);
                if (rc != EXIT_OK)
                    return rc;
            }

            if (icononly)
                return EXIT_OK;

            return SetFolderIcon(Path.GetDirectoryName(iconFile), iconFile);
        }

        private static int CreateIcon(string filename, out string iconFile)
        {
            string label = Path.GetFileNameWithoutExtension(filename);
            iconFile = Path.Combine(Path.GetDirectoryName(filename), label + ".ico");

            Bitmap bmpImage;
            try
            {
                bmpImage = LoadBitmap(filename);
            }
            catch (Exception e)
            {
                return Fail(EXIT_INPUT, "Cannot read image " + filename + ": " + e.Message);
            }

            List<Bitmap> layers = new List<Bitmap>();
            string tempFile = null;
            try
            {
                using (bmpImage)
                {
                    Rectangle cropArea;
                    if (bmpImage.Size.Width > bmpImage.Size.Height)
                        cropArea = new Rectangle((bmpImage.Size.Width - bmpImage.Size.Height) / 2, 0, bmpImage.Size.Height, bmpImage.Size.Height);
                    else
                        cropArea = new Rectangle(0, (bmpImage.Size.Height - bmpImage.Size.Width) / 2, bmpImage.Size.Width, bmpImage.Size.Width);

                    MultiIcon mIcon = new MultiIcon();
                    SingleIcon sIcon = mIcon.Add(label);
                    foreach (int size in IconSizes)
                    {
                        Bitmap layer = Resample(bmpImage, cropArea, size);
                        layers.Add(layer);
                        if (sharpen > 0 && size <= SharpenMaxLayer)
                            SharpenLayer(layer, sharpen / 100.0);
                        IconImage image = sIcon.Add(layer);
                        // 256 px layer as PNG (Vista+ format): ~270 KB uncompressed BMP otherwise. Smaller layers stay BMP.
                        if (size >= 256 && !noPng)
                            image.IconImageFormat = IconImageFormat.PNG;
                    }

                    // Write to a temp file first, then replace: a failed save never leaves a broken <name>.ico behind.
                    tempFile = iconFile + ".tmp";
                    DeleteIfExists(tempFile);
                    sIcon.Save(tempFile);
                }

                DeleteIfExists(iconFile);  // overwrite: re-runs must not accumulate "<name> (n).ico"
                File.Move(tempFile, iconFile);
                tempFile = null;

                if (hidden)
                    File.SetAttributes(iconFile, File.GetAttributes(iconFile) | FileAttributes.Hidden);
                return EXIT_OK;
            }
            catch (Exception e)
            {
                return Fail(EXIT_ICON, "Could not create icon " + iconFile + ": " + e.Message);
            }
            finally
            {
                foreach (Bitmap layer in layers)
                    layer.Dispose();
                if (tempFile != null)
                    try { DeleteIfExists(tempFile); } catch { }
            }
        }

        // Load fully into memory so the source image is not locked while the process runs.
        private static Bitmap LoadBitmap(string filename)
        {
            byte[] data = File.ReadAllBytes(filename);
            using (MemoryStream ms = new MemoryStream(data))
            using (Image img = Image.FromStream(ms))
                return new Bitmap(img);
        }

        private static Bitmap Resample(Bitmap src, Rectangle crop, int size)
        {
            Bitmap dst = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(dst))
                using (ImageAttributes attributes = new ImageAttributes())
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    attributes.SetWrapMode(WrapMode.TileFlipXY); // no dark/transparent fringe at the edges
                    g.DrawImage(src, new Rectangle(0, 0, size, size), crop.X, crop.Y, crop.Width, crop.Height, GraphicsUnit.Pixel, attributes);
                }
                return dst;
            }
            catch
            {
                dst.Dispose();
                throw;
            }
        }

        // Unsharp mask for the small layers, built so that nothing appears outside the object:
        // - Luminance only (no colour fringes), compared with an alpha-weighted Gaussian mean so transparent pixels
        //   never take part.
        // - Only pixels whose 3x3 neighbourhood is fully opaque are changed. Partial-alpha (anti-aliased) edge pixels
        //   and the opaque pixels touching them keep their colour, so no outline appears on any background.
        // - Alpha is never changed: the silhouette, its anti-aliasing and real see-through areas stay as resampled.
        private static void SharpenLayer(Bitmap bmp, double amount)
        {
            int w = bmp.Width, h = bmp.Height, n = w * h;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] px = new byte[stride * h];
                Marshal.Copy(data.Scan0, px, 0, px.Length);

                double[] a = new double[n], pr = new double[n], pg = new double[n], pb = new double[n];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x, o = y * stride + x * 4;
                        a[i] = px[o + 3] / 255.0;
                        pb[i] = px[o] * a[i];
                        pg[i] = px[o + 1] * a[i];
                        pr[i] = px[o + 2] * a[i];
                    }

                double[] kernel = GaussianKernel(SharpenSigma);
                double[] ab = Blur(a, w, h, kernel), rb = Blur(pr, w, h, kernel), gb = Blur(pg, w, h, kernel), bb = Blur(pb, w, h, kernel);

                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x, o = y * stride + x * 4;
                        if (a[i] <= 0)
                            continue;

                        if (OpaqueNeighbourhood(a, w, h, x, y))
                        {
                            double B = px[o], G = px[o + 1], R = px[o + 2];
                            double mean = ab[i] > 1e-6 ? Luminance(rb[i] / ab[i], gb[i] / ab[i], bb[i] / ab[i]) : Luminance(R, G, B);
                            double d = amount * (Luminance(R, G, B) - mean);
                            px[o] = ToByte(B + d);
                            px[o + 1] = ToByte(G + d);
                            px[o + 2] = ToByte(R + d);
                        }
                    }

                Marshal.Copy(px, 0, data.Scan0, px.Length);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static double Luminance(double r, double g, double b)
        {
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;   // Rec. 709
        }

        private static byte ToByte(double v)
        {
            return (byte)Math.Round(Math.Min(255.0, Math.Max(0.0, v)));
        }

        // True when the pixel and its 8 neighbours are fully opaque (pixels outside the layer count as transparent).
        private static bool OpaqueNeighbourhood(double[] a, int w, int h, int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx, yy = y + dy;
                    if (xx < 0 || yy < 0 || xx >= w || yy >= h || a[yy * w + xx] < 1.0)
                        return false;
                }
            return true;
        }

        private static double[] GaussianKernel(double sigma)
        {
            int r = Math.Max(1, (int)Math.Ceiling(3 * sigma));
            double[] k = new double[2 * r + 1];
            double sum = 0;
            for (int i = -r; i <= r; i++)
                sum += k[i + r] = Math.Exp(-(i * i) / (2 * sigma * sigma));
            for (int i = 0; i < k.Length; i++)
                k[i] /= sum;
            return k;
        }

        // Separable Gaussian blur, edge pixels repeated.
        private static double[] Blur(double[] src, int w, int h, double[] k)
        {
            int r = k.Length / 2;
            double[] tmp = new double[src.Length], dst = new double[src.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double s = 0;
                    for (int j = -r; j <= r; j++)
                        s += k[j + r] * src[Math.Min(h - 1, Math.Max(0, y + j)) * w + x];
                    tmp[y * w + x] = s;
                }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double s = 0;
                    for (int j = -r; j <= r; j++)
                        s += k[j + r] * tmp[y * w + Math.Min(w - 1, Math.Max(0, x + j))];
                    dst[y * w + x] = s;
                }
            return dst;
        }

        private static void DeleteIfExists(string file)
        {
            if (File.Exists(file))
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
        }

        [DllImport("Shell32.dll", CharSet = CharSet.Auto)]
        private static extern UInt32 SHGetSetFolderCustomSettings(ref LPSHFOLDERCUSTOMSETTINGS pfcs, string pszPath, UInt32 dwReadWrite);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct LPSHFOLDERCUSTOMSETTINGS
        {
            public UInt32 dwSize;
            public UInt32 dwMask;
            public IntPtr pvid;
            public string pszWebViewTemplate;
            public UInt32 cchWebViewTemplate;
            public string pszWebViewTemplateVersion;
            public string pszInfoTip;
            public UInt32 cchInfoTip;
            public IntPtr pclsid;
            public UInt32 dwFlags;
            public string pszIconFile;
            public UInt32 cchIconFile;
            public int iIconIndex;
            public string pszLogo;
            public UInt32 cchLogo;
        }

        private static int SetFolderIcon(string path, string iconpath)
        {
            string ini = Path.Combine(path, "desktop.ini");
            string iconName = Path.GetFileName(iconpath);
            try
            {
                LPSHFOLDERCUSTOMSETTINGS FolderSettings = new LPSHFOLDERCUSTOMSETTINGS
                {
                    dwSize = (UInt32)Marshal.SizeOf(typeof(LPSHFOLDERCUSTOMSETTINGS)),
                    dwMask = FCSM_ICONFILE,
                    pszIconFile = iconpath,
                    iIconIndex = 0
                };

                UInt32 HRESULT = SHGetSetFolderCustomSettings(ref FolderSettings, path, FCS_FORCEWRITE);
                if (HRESULT != 0)
                    return Fail(EXIT_FOLDER, string.Format("SHGetSetFolderCustomSettings failed for {0}: HRESULT 0x{1:X8}", path, HRESULT));
                if (!File.Exists(ini))
                    return Fail(EXIT_FOLDER, "desktop.ini was not created in " + path);

                // Key-level writes: every other key / section already in desktop.ini survives.
                // Paths stay RELATIVE (the shell call above wrote the absolute path).
                List<string[]> entries = new List<string[]>
                {
                    // specifies an icon for the folder (ico, bmp, exe, dll, icl), eg.: c:\test.ico or text.ico for use of relative path
                    new[] { ".ShellClassInfo", "IconFile", iconName },
                    //  specifies the index for an icon (0=first icon), if negative it's a resource ID
                    new[] { ".ShellClassInfo", "IconIndex", "0" },
                    // specifies an icon for the folder, see IconFile and IconIndex (Vista and up)
                    new[] { ".ShellClassInfo", "IconResource", iconName + ",0" },
                    // Prevent warning deleting a 'system' directory
                    new[] { ".ShellClassInfo", "ConfirmFileOp", "0" }
                };
                if (folderType != null)
                    entries.Add(new[] { "ViewState", "FolderType", folderType });
                WriteIniValues(ini, entries);

                // Explorer only honours desktop.ini in a ReadOnly or System folder (the shell call normally sets it).
                DirectoryInfo di = new DirectoryInfo(path);
                if ((di.Attributes & (FileAttributes.ReadOnly | FileAttributes.System)) == 0)
                    di.Attributes |= FileAttributes.ReadOnly;
                return EXIT_OK;
            }
            catch (Exception e)
            {
                return Fail(EXIT_FOLDER, "Could not set folder icon for " + path + ": " + e.Message);
            }
        }

        private static int ClearFolderIcon(string target)
        {
            string folder;
            try
            {
                // Get the full path of the folder
                folder = Path.GetFullPath(target);
            }
            catch (Exception e)
            {
                return Fail(EXIT_INPUT, "Invalid path '" + target + "': " + e.Message);
            }

            if (!Directory.Exists(folder))
                return Fail(EXIT_INPUT, "Directory does not exist: " + folder);

            string ini = Path.Combine(folder, "desktop.ini");
            try
            {
                // Read before the shell call removes it
                string ownIcon = full ? FindOwnIcon(folder, ini) : null;

                LPSHFOLDERCUSTOMSETTINGS FolderSettings = new LPSHFOLDERCUSTOMSETTINGS
                {
                    dwSize = (UInt32)Marshal.SizeOf(typeof(LPSHFOLDERCUSTOMSETTINGS)),
                    dwMask = FCSM_ICONFILE
                };
                UInt32 HRESULT = SHGetSetFolderCustomSettings(ref FolderSettings, folder, FCS_FORCEWRITE);
                if (HRESULT != 0)
                    return Fail(EXIT_FOLDER, string.Format("SHGetSetFolderCustomSettings failed for {0}: HRESULT 0x{1:X8}", folder, HRESULT));

                if (!full)
                    return EXIT_OK;

                if (File.Exists(ini))
                {
                    List<string[]> entries = new List<string[]>
                    {
                        new[] { ".ShellClassInfo", "IconFile", null },
                        new[] { ".ShellClassInfo", "IconIndex", null },
                        new[] { ".ShellClassInfo", "IconResource", null },
                        new[] { ".ShellClassInfo", "ConfirmFileOp", null },
                        new[] { "ViewState", "FolderType", null }
                    };
                    // Empty Mode= / Vid= were written by earlier FolderIcon versions; non-empty values are not ours.
                    foreach (string key in new[] { "Mode", "Vid" })
                        if (ReadIniValue(ini, "ViewState", key) == string.Empty)
                            entries.Add(new[] { "ViewState", key, null });
                    WriteIniValues(ini, entries);

                    if (!IniHasKeys(ini))
                    {
                        DeleteIfExists(ini);
                        DirectoryInfo di = new DirectoryInfo(folder);
                        di.Attributes &= ~FileAttributes.ReadOnly;
                    }
                }

                if (ownIcon != null)
                    DeleteIfExists(ownIcon);
                return EXIT_OK;
            }
            catch (Exception e)
            {
                return Fail(EXIT_FOLDER, "Could not clear folder icon for " + folder + ": " + e.Message);
            }
        }

        // The .ico named in IconResource (or IconFile), only when it is an .ico inside this folder.
        private static string FindOwnIcon(string folder, string ini)
        {
            if (!File.Exists(ini))
                return null;
            string value = ReadIniValue(ini, ".ShellClassInfo", "IconResource");
            if (string.IsNullOrEmpty(value))
                value = ReadIniValue(ini, ".ShellClassInfo", "IconFile");
            if (string.IsNullOrEmpty(value) || value.IndexOf('%') >= 0)
                return null;

            int comma = value.LastIndexOf(',');
            if (comma >= 0 && int.TryParse(value.Substring(comma + 1).Trim(), out _))
                value = value.Substring(0, comma);
            value = value.Trim().Trim('"');

            try
            {
                string icon = Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(folder, value));
                if (!string.Equals(Path.GetExtension(icon), ".ico", StringComparison.OrdinalIgnoreCase))
                    return null;
                if (!string.Equals(Path.GetDirectoryName(icon).TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return null;
                return icon;
            }
            catch
            {
                return null;
            }
        }

        // entries: { section, key, value }; value null deletes the key.
        private static void WriteIniValues(string ini, List<string[]> entries)
        {
            FileAttributes original = File.GetAttributes(ini);
            File.SetAttributes(ini, FileAttributes.Normal);
            try
            {
                EnsureUnicodeIfNeeded(ini, entries);
                foreach (string[] entry in entries)
                {
                    if (!WritePrivateProfileString(entry[0], entry[1], entry[2], ini))
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not write " + entry[1] + " to " + ini);
                }
            }
            finally
            {
                if (File.Exists(ini))
                    File.SetAttributes(ini, original | FileAttributes.Hidden | FileAttributes.System);
            }
        }

        // WritePrivateProfileString writes ANSI into an ANSI file: convert to UTF-16 first when a value is not ANSI-safe.
        private static void EnsureUnicodeIfNeeded(string ini, List<string[]> entries)
        {
            bool ansiSafe = true;
            foreach (string[] entry in entries)
                foreach (string s in entry)
                    if (s != null && Encoding.Default.GetString(Encoding.Default.GetBytes(s)) != s)
                        ansiSafe = false;
            if (ansiSafe)
                return;

            byte[] bytes = File.ReadAllBytes(ini);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return; // already UTF-16 LE
            string text;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            else
                text = Encoding.Default.GetString(bytes);
            File.WriteAllText(ini, text, Encoding.Unicode);
        }

        private static string ReadIniValue(string ini, string section, string key)
        {
            const string missing = "\u0001<missing>";
            StringBuilder sb = new StringBuilder(4096);
            GetPrivateProfileString(section, key, missing, sb, (UInt32)sb.Capacity, ini);
            string value = sb.ToString();
            return value == missing ? null : value;
        }

        private static bool IniHasKeys(string ini)
        {
            foreach (string line in File.ReadAllLines(ini, Encoding.Default))
            {
                string t = line.Trim();
                if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("["))
                    continue;
                return true;
            }
            return false;
        }

        // GUI-subsystem exe: started from a console without redirection it has no std handles.
        // Attach to the parent's console so messages are visible; redirected handles (batch callers) are left alone.
        private static void ConnectConsole()
        {
            if (!HasStdHandle(STD_OUTPUT_HANDLE) && !HasStdHandle(STD_ERROR_HANDLE))
                AttachConsole(-1);
        }

        private static bool HasStdHandle(int which)
        {
            IntPtr h = GetStdHandle(which);
            return h != IntPtr.Zero && h != new IntPtr(-1) && GetFileType(h) != FILE_TYPE_UNKNOWN;
        }

        private enum FolderType
        {
            Documents,
            Pictures,
            Music,
            Videos,
            Generic
        }

        private enum DefaultDropEffect
        {
            Copy = 1,
            Move = 2,
            Shortcut = 4
        }


        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeConsole();

        private const UInt32 SEM_FAILCRITICALERRORS = 0x0001;
        private const UInt32 SEM_NOGPFAULTERRORBOX = 0x0002;
        private const UInt32 SEM_NOOPENFILEERRORBOX = 0x8000;
        private const int STD_OUTPUT_HANDLE = -11;
        private const int STD_ERROR_HANDLE = -12;
        private const UInt32 FILE_TYPE_UNKNOWN = 0;

        [DllImport("kernel32.dll")]
        private static extern UInt32 SetErrorMode(UInt32 uMode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll")]
        private static extern UInt32 GetFileType(IntPtr hFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WritePrivateProfileString(string lpAppName, string lpKeyName, string lpString, string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern UInt32 GetPrivateProfileString(string lpAppName, string lpKeyName, string lpDefault, StringBuilder lpReturnedString, UInt32 nSize, string lpFileName);
    }
}