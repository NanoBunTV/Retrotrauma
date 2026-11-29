#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Retrotrauma.Common
{
    /// <summary>
    /// Copies the ROMs that ship with the mod into the player's ROM folder.
    ///
    /// They are copied rather than read from the mod folder because the Workshop replaces
    /// the mod folder on every update, and battery saves are written next to the ROM. A
    /// small ledger records what was copied, so:
    /// <list type="bullet">
    /// <item>a ROM the player deleted is not put back;</item>
    /// <item>a ROM the mod updated replaces the old copy, unless the player changed that file;</item>
    /// <item>a player's own file with the same name is never overwritten.</item>
    /// </list>
    /// </summary>
    public static class BundledRoms
    {
        /// <summary>Subfolder of the ROM folder holding boot ROMs, and of the mod's Content/ROMs that ships them.</summary>
        public const string BiosFolderName = "BIOS";

        public const string DmgBootRomName = "dmg_boot.bin";
        public const string CgbBootRomName = "cgb_boot.bin";

        public static bool IsBootRom(string path)
        {
            string name = Path.GetFileName(path);
            return string.Equals(name, DmgBootRomName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, CgbBootRomName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The boot ROM for a console from the BIOS folder, or null when it is missing,
        /// unreadable or the wrong size. Never throws.
        /// </summary>
        public static byte[] LoadBootRom(string romFolder, Emulator.HardwareMode mode)
        {
            try
            {
                string name = mode == Emulator.HardwareMode.Cgb ? CgbBootRomName : DmgBootRomName;
                string path = Path.Combine(romFolder, BiosFolderName, name);
                if (!File.Exists(path)) return null;
                byte[] data = File.ReadAllBytes(path);
                return Emulator.GameBoy.IsValidBootRom(data, mode) ? data : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Ledger file in the ROM folder: one "file name|sha256 as copied" per line.</summary>
        public const string LedgerName = "bundled-roms.txt";

        /// <summary>Copies what needs copying. Returns the file names copied or updated. Never throws.</summary>
        /// <param name="include">Which files in <paramref name="sourceFolder"/> to install; ROMs by default.</param>
        public static List<string> Install(string sourceFolder, string romFolder, Action<string> log = null, Func<string, bool> include = null)
        {
            var installed = new List<string>();

            try
            {
                if (string.IsNullOrEmpty(sourceFolder) || !Directory.Exists(sourceFolder)) return installed;
                Directory.CreateDirectory(romFolder);

                string ledgerPath = Path.Combine(romFolder, LedgerName);
                Dictionary<string, string> ledger = ReadLedger(ledgerPath);
                bool ledgerChanged = false;

                IEnumerable<string> sources = include == null
                    ? RomLibrary.Find(sourceFolder)
                    : Directory.GetFiles(sourceFolder).Where(include).OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

                foreach (string source in sources)
                {
                    string name = Path.GetFileName(source);
                    string target = Path.Combine(romFolder, name);
                    string bundledHash = TetrisHighScore.Sha256(File.ReadAllBytes(source));

                    try
                    {
                        if (!File.Exists(target))
                        {
                            // Copied before and gone now: the player removed it on purpose.
                            if (ledger.ContainsKey(name)) continue;
                        }
                        else
                        {
                            string currentHash = TetrisHighScore.Sha256(File.ReadAllBytes(target));
                            if (currentHash == bundledHash)
                            {
                                if (!ledger.ContainsKey(name)) { ledger[name] = bundledHash; ledgerChanged = true; }
                                continue;
                            }

                            // Only replace a file we put there ourselves and nobody has touched since.
                            if (!ledger.TryGetValue(name, out string copiedHash) || copiedHash != currentHash) continue;
                        }

                        File.Copy(source, target, overwrite: true);
                        ledger[name] = bundledHash;
                        ledgerChanged = true;
                        installed.Add(name);
                    }
                    catch (Exception e)
                    {
                        log?.Invoke($"Could not install bundled ROM {name}: {e.Message}");
                    }
                }

                if (ledgerChanged) WriteLedger(ledgerPath, ledger);
            }
            catch (Exception e)
            {
                log?.Invoke($"Could not install bundled ROMs: {e.Message}");
            }

            return installed;
        }

        private static Dictionary<string, string> ReadLedger(string path)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return result;

            foreach (string line in File.ReadAllLines(path))
            {
                int bar = line.IndexOf('|');
                if (bar <= 0) continue;
                result[line.Substring(0, bar).Trim()] = line.Substring(bar + 1).Trim();
            }
            return result;
        }

        private static void WriteLedger(string path, Dictionary<string, string> ledger)
        {
            var lines = new List<string>
            {
                "# ROMs Retrotrauma copied here from the mod. Delete a ROM and it stays deleted."
            };
            lines.AddRange(ledger.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => $"{kv.Key}|{kv.Value}"));
            File.WriteAllLines(path, lines);
        }
    }
}
