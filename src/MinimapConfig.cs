using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace MinimapGpsHide
{
    /// <summary>
    /// Reads the SE MiniMap (1939217705) storage XML.
    /// SE writes the XML with an encoding="utf-16" declaration, but the bytes may be UTF-8/ASCII
    /// (observed in the current save) or real UTF-16LE/BE, so decode bytes explicitly first.
    /// </summary>
    internal sealed class MinimapConfig
    {
        // Defaults match MiniMap.BaseSaveData.
        public bool ShowMap = true;
        public bool HideMapWithHUD = true;
        public bool HideMapInMenus = false;
        public bool ShowOnlyInCockpit = false;
        public bool TSSMode = false;
        public double MapRange = 2500;
        public float OriginX = 0f;
        public float OriginY = 0f;

        // Defaults match MiniMap.AdminSaveData.
        public bool TSSModeOnly = false;
        public bool CockpitModeOnly = false;

        public bool BaseFileExists = false;
        public bool AdminFileExists = false;
        public string BasePath = "";
        public string AdminPath = "";

        public static string TryReadText(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    return null;

                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length == 0)
                    return "";

                if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                    return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
                if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                    return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                    return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

                // UTF-16 without BOM heuristic: a high proportion of zero bytes.
                int zeros = 0;
                int sample = Math.Min(bytes.Length, 512);
                for (int i = 0; i < sample; i++)
                {
                    if (bytes[i] == 0)
                        zeros++;
                }
                if (zeros > sample / 4)
                    return Encoding.Unicode.GetString(bytes);

                return Encoding.UTF8.GetString(bytes);
            }
            catch
            {
                return null;
            }
        }

        public static MinimapConfig Load(string basePath, string adminPath)
        {
            MinimapConfig cfg = new MinimapConfig();
            cfg.BasePath = basePath ?? "";
            cfg.AdminPath = adminPath ?? "";

            string text = TryReadText(basePath);
            if (text != null)
            {
                cfg.BaseFileExists = true;
                try
                {
                    XElement root = XDocument.Parse(text).Root;
                    if (root != null)
                    {
                        cfg.ShowMap = ReadBool(root, "ShowMap", cfg.ShowMap);
                        cfg.HideMapWithHUD = ReadBool(root, "HideMapWithHUD", cfg.HideMapWithHUD);
                        cfg.HideMapInMenus = ReadBool(root, "HideMapInMenus", cfg.HideMapInMenus);
                        cfg.ShowOnlyInCockpit = ReadBool(root, "ShowOnlyInCockpit", cfg.ShowOnlyInCockpit);
                        cfg.TSSMode = ReadBool(root, "TSSMode", cfg.TSSMode);
                        cfg.MapRange = ReadDouble(root, "MapRange", cfg.MapRange);

                        XElement origin = root.Element("Origin");
                        if (origin != null)
                        {
                            cfg.OriginX = (float)ReadDoubleAttribute(origin, "x", 0);
                            cfg.OriginY = (float)ReadDoubleAttribute(origin, "y", 0);
                        }
                    }
                }
                catch
                {
                    // Keep defaults on malformed XML.
                }
            }

            string adminText = TryReadText(adminPath);
            if (adminText != null)
            {
                cfg.AdminFileExists = true;
                try
                {
                    XElement root = XDocument.Parse(adminText).Root;
                    if (root != null)
                    {
                        cfg.TSSModeOnly = ReadBool(root, "TSSModeOnly", false);
                        cfg.CockpitModeOnly = ReadBool(root, "CockpitModeOnly", false);
                    }
                }
                catch
                {
                    // Keep defaults on malformed XML.
                }
            }

            return cfg;
        }

        private static bool ReadBool(XElement root, string name, bool defaultValue)
        {
            XElement e = root.Element(name);
            if (e == null)
                return defaultValue;
            bool value;
            if (bool.TryParse(e.Value.Trim(), out value))
                return value;
            return defaultValue;
        }

        private static double ReadDouble(XElement root, string name, double defaultValue)
        {
            XElement e = root.Element(name);
            if (e == null)
                return defaultValue;
            return ParseDouble(e.Value, defaultValue);
        }

        private static double ReadDoubleAttribute(XElement e, string name, double defaultValue)
        {
            XAttribute a = e.Attribute(name);
            if (a == null)
                return defaultValue;
            return ParseDouble(a.Value, defaultValue);
        }

        private static double ParseDouble(string text, double defaultValue)
        {
            if (string.IsNullOrEmpty(text))
                return defaultValue;
            double value;
            if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return value;
            if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value))
                return value;
            return defaultValue;
        }
    }
}
