#nullable disable
using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace Retrotrauma.Common
{
    /// <summary>
    /// Reads Game Boy Tetris's live score out of work RAM and keeps a persistent best.
    ///
    /// Tetris keeps the score at 0xC0A0 as three bytes of packed BCD, least significant
    /// pair first -- verified against this exact ROM by running it headlessly and matching
    /// the bytes to the digits drawn on screen (0x33,0x00,0x00 while the panel read 33).
    ///
    /// That address is a property of one specific build, so the whole feature is gated on
    /// the ROM's SHA-256. Swap the cartridge and scoring silently switches itself off
    /// rather than recording numbers scraped from unrelated memory.
    /// </summary>
    public static class TetrisHighScore
    {
        /// <summary>Score location in work RAM: 3 bytes of packed BCD, low pair first.</summary>
        public const int ScoreAddress = 0xC0A0;

        /// <summary>Six BCD digits is all the counter holds.</summary>
        public const int MaxScore = 999999;

        /// <summary>SHA-256 of the Game Boy Tetris ROM this was verified against.</summary>
        public const string SupportedRomSha256 =
            "0D6535AEF23969C7E5AF2B077ACADDB4A445B3D0DF7BF34C8ACEF07B51B015C3";

        /// <summary>
        /// Decodes the three score bytes. Every nibble must be a decimal digit; anything
        /// else means we are not looking at a live score and the read is rejected.
        /// </summary>
        public static bool TryDecodeScore(byte low, byte mid, byte high, out int score)
        {
            score = 0;

            if (!TryDecodePair(low, out int lowPair)) return false;
            if (!TryDecodePair(mid, out int midPair)) return false;
            if (!TryDecodePair(high, out int highPair)) return false;

            score = lowPair + midPair * 100 + highPair * 10000;
            return true;
        }

        private static bool TryDecodePair(byte value, out int pair)
        {
            int tens = value >> 4;
            int units = value & 0x0F;

            if (tens > 9 || units > 9)
            {
                pair = 0;
                return false;
            }

            pair = tens * 10 + units;
            return true;
        }

        public static string Sha256(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                var text = new char[hash.Length * 2];
                for (int i = 0; i < hash.Length; i++)
                {
                    text[i * 2] = HexDigit(hash[i] >> 4);
                    text[i * 2 + 1] = HexDigit(hash[i] & 0x0F);
                }
                return new string(text);
            }
        }

        private static char HexDigit(int value) => (char)(value < 10 ? '0' + value : 'A' + (value - 10));

        /// <summary>True when this is the exact ROM the score address was verified against.</summary>
        public static bool IsSupportedRom(byte[] rom)
        {
            if (rom == null) return false;
            return string.Equals(Sha256(rom), SupportedRomSha256, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The high score file lives beside its ROM, like a save would.</summary>
        public static string FilePathFor(string romPath)
        {
            if (string.IsNullOrEmpty(romPath)) return null;
            return Path.ChangeExtension(romPath, ".highscore");
        }

        public static int Load(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return 0;

                string text = File.ReadAllText(path).Trim();
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                    return 0;

                return value < 0 ? 0 : Math.Min(value, MaxScore);
            }
            catch (Exception)
            {
                // A corrupt high score is not worth failing a boot over.
                return 0;
            }
        }

        public static bool Save(string path, int score)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return false;

                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);

                File.WriteAllText(path, score.ToString(CultureInfo.InvariantCulture));
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Watches the live score and remembers the best.
    ///
    /// Sampling the running score and keeping the maximum captures the final score at game
    /// over without needing to detect game over at all: within a game the score only ever
    /// climbs, and starting a new game resets it to zero, so the peak *is* the last final
    /// score. It also survives the player closing the console mid-game.
    /// </summary>
    public sealed class HighScoreTracker
    {
        public int HighScore { get; private set; }

        /// <summary>Set when <see cref="HighScore"/> has moved since the last flush.</summary>
        public bool Dirty { get; private set; }

        public HighScoreTracker(int startingHighScore = 0)
        {
            HighScore = Math.Max(0, startingHighScore);
        }

        /// <summary>Feeds in a raw memory read. Returns true when a new best was set.</summary>
        public bool Observe(byte low, byte mid, byte high)
        {
            if (!TetrisHighScore.TryDecodeScore(low, mid, high, out int score)) return false;
            return Observe(score);
        }

        public bool Observe(int score)
        {
            if (score <= HighScore || score > TetrisHighScore.MaxScore) return false;

            HighScore = score;
            Dirty = true;
            return true;
        }

        public void MarkClean() => Dirty = false;
    }
}
