using System;
using System.IO;
using Retrotrauma.Common;
using Retrotrauma.Emulator;

namespace Retrotrauma;

/// <summary>
/// One running cartridge: the emulator, its battery save and its high score. There is
/// only ever one, shared by every Game Boy item, and it is never torn down while
/// Barotrauma runs -- close the window mid-game, open it again later, and the same piece
/// is still falling. Free of drawing and input so the window can stay about presentation.
/// </summary>
internal sealed class ConsoleSession
{
    /// <summary>The DMG's real frame rate: 4194304 Hz / 70224 cycles per frame.</summary>
    public const double FrameSeconds = 70224.0 / 4194304.0;

    /// <summary>Stereo frames of audio we try to keep queued (~33 ms).</summary>
    private const int AudioCushionFrames = 1600;

    /// <summary>Above this much queued audio (~200 ms) a frame is skipped to claw back latency.</summary>
    private const int AudioCeilingFrames = 9600;

    private readonly HighScoreTracker? _highScore;
    private readonly string? _highScorePath;
    private double _accumulator;

    public GameBoy GameBoy { get; private set; }
    public string RomPath { get; }
    public string Title { get; }

    /// <summary>True for the exact original Tetris ROM the score address was verified against.</summary>
    public bool TracksHighScore => _highScore != null;
    public int HighScore => _highScore?.HighScore ?? 0;

    /// <summary>Set whenever a new frame has been produced since the host last looked.</summary>
    public bool FrameDirty { get; set; }

    private ConsoleSession(string romPath, GameBoy gameBoy, byte[] rom)
    {
        RomPath = romPath;
        GameBoy = gameBoy;
        Title = string.IsNullOrEmpty(gameBoy.Cartridge.Title) ? Path.GetFileNameWithoutExtension(romPath) : gameBoy.Cartridge.Title;

        if (TetrisHighScore.IsSupportedRom(rom))
        {
            _highScorePath = TetrisHighScore.FilePathFor(romPath);
            _highScore = new HighScoreTracker(TetrisHighScore.Load(_highScorePath));
        }
    }

    /// <summary>
    /// Builds the console for a cartridge, starting from the boot ROM in the BIOS folder
    /// (logo and chime) when the setting allows and a valid one is there.
    /// </summary>
    private static GameBoy CreateMachine(Cartridge cartridge)
    {
        HardwareMode mode = GameBoy.PickMode(cartridge);
        byte[]? boot = RetroSettings.BootAnimation.Value ? BundledRoms.LoadBootRom(RetroSettings.RomFolder, mode) : null;
        return new GameBoy(cartridge, GameBoyAudio.OutputRate, mode, boot);
    }

    /// <summary>Loads a cartridge. Returns null and an error message when it cannot run.</summary>
    public static ConsoleSession? TryLoad(string romPath, out string error)
    {
        error = "";
        try
        {
            byte[] rom = File.ReadAllBytes(romPath);
            string save = Path.ChangeExtension(romPath, ".sav");
            var cartridge = new Cartridge(rom, save);
            var gameBoy = CreateMachine(cartridge);
            return new ConsoleSession(romPath, gameBoy, rom);
        }
        catch (Exception e)
        {
            error = e.Message;
            return null;
        }
    }

    /// <summary>
    /// Advances emulated time by <paramref name="deltaTime"/> seconds at the console's real
    /// frame rate, nudged to keep the audio queue between its cushion and its ceiling.
    /// </summary>
    public void Advance(float deltaTime, JoypadButton input, bool audioRunning)
    {
        GameBoy.SetInput(input);

        _accumulator += deltaTime;

        // A long hitch (a level loading, the debugger) is dropped rather than replayed.
        if (_accumulator > FrameSeconds * 4) _accumulator = FrameSeconds * 4;

        int frames = 0;
        while (_accumulator >= FrameSeconds)
        {
            _accumulator -= FrameSeconds;
            frames++;
        }

        if (audioRunning)
        {
            int buffered = GameBoy.Apu.BufferedFrames;
            if (buffered < AudioCushionFrames) frames++;
            else if (buffered > AudioCeilingFrames && frames > 0) frames--;
        }

        for (int i = 0; i < frames; i++) RunFrame();
    }

    /// <summary>Runs a few frames straight away so there is audio queued before playback starts.</summary>
    public void Prime(int frames)
    {
        for (int i = 0; i < frames; i++) RunFrame();
    }

    private void RunFrame()
    {
        GameBoy.RunFrame();
        FrameDirty = true;
        ObserveScore();
    }

    private void ObserveScore()
    {
        if (_highScore == null) return;

        Bus bus = GameBoy.Bus;
        byte low = bus.Read(TetrisHighScore.ScoreAddress);
        byte mid = bus.Read(TetrisHighScore.ScoreAddress + 1);
        byte high = bus.Read(TetrisHighScore.ScoreAddress + 2);
        _highScore.Observe(low, mid, high);
    }

    /// <summary>Writes the battery save and high score if they changed. Safe to call often.</summary>
    public void Flush()
    {
        try
        {
            GameBoy.SaveBatteryRam();
        }
        catch (Exception e)
        {
            Plugin.LogError($"Could not write the battery save for {Path.GetFileName(RomPath)}: {e.Message}");
        }

        if (_highScore != null && _highScore.Dirty && _highScorePath != null)
        {
            if (TetrisHighScore.Save(_highScorePath, _highScore.HighScore)) _highScore.MarkClean();
        }
    }

    /// <summary>Power-cycles the console: flushes saves, then boots the cartridge from scratch.</summary>
    public void Reset()
    {
        Flush();
        try
        {
            byte[] rom = File.ReadAllBytes(RomPath);
            var cartridge = new Cartridge(rom, Path.ChangeExtension(RomPath, ".sav"));
            GameBoy = CreateMachine(cartridge);
            _accumulator = 0;
            FrameDirty = true;
        }
        catch (Exception e)
        {
            Plugin.LogError($"Reset failed, keeping the running game: {e.Message}");
        }
    }
}
