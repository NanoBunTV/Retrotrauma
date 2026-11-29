#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Retrotrauma.Common
{
    /// <summary>
    /// The folder players drop their cartridges into. Lives in Barotrauma's user data, not
    /// the mod folder, because the Workshop replaces the mod folder on every update.
    /// </summary>
    public static class RomLibrary
    {
        /// <summary>Name of the subfolder, inside the plugin's save folder, that holds ROMs.</summary>
        public const string FolderName = "ROMs";

        private static readonly string[] Extensions = { ".gb", ".gbc" };

        public static bool IsRom(string path)
        {
            string extension = Path.GetExtension(path);
            return Extensions.Any(e => string.Equals(e, extension, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Every .gb/.gbc file directly in <paramref name="folder"/>, sorted by name. Never throws.</summary>
        public static List<string> Find(string folder)
        {
            var result = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return result;
                result.AddRange(Directory.GetFiles(folder).Where(IsRom));
                result.Sort((a, b) => string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception)
            {
                // An unreadable folder is the same as an empty one.
            }
            return result;
        }

        /// <summary>
        /// The ROM to boot: the remembered one if it still exists, otherwise the only one
        /// present. Null when the player has to pick (none, or several and no memory).
        /// </summary>
        public static string Resolve(string folder, string rememberedFileName)
        {
            List<string> roms = Find(folder);

            if (!string.IsNullOrEmpty(rememberedFileName))
            {
                string match = roms.FirstOrDefault(r =>
                    string.Equals(Path.GetFileName(r), rememberedFileName, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }

            return roms.Count == 1 ? roms[0] : null;
        }

        /// <summary>The cartridge title from the header, falling back to the file name.</summary>
        public static string DisplayName(string romPath)
        {
            string file = Path.GetFileName(romPath);
            try
            {
                using (var stream = File.OpenRead(romPath))
                {
                    if (stream.Length < 0x150) return file;
                    var header = new byte[0x150];
                    if (stream.Read(header, 0, header.Length) != header.Length) return file;

                    var title = new System.Text.StringBuilder();
                    for (int i = 0x134; i < 0x144; i++)
                    {
                        byte b = header[i];
                        if (b == 0 || b < 0x20 || b > 0x7E) break;
                        title.Append((char)b);
                    }

                    bool color = (header[0x143] & 0x80) != 0;
                    string name = title.ToString().Trim();
                    if (name.Length == 0) return file;
                    return $"{name}{(color ? "  (Color)" : "")}  -  {file}";
                }
            }
            catch (Exception)
            {
                return file;
            }
        }
    }
}
