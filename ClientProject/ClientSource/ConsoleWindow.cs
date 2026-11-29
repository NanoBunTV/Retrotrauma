using System;
using System.Collections.Generic;
using System.IO;
using Barotrauma;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Retrotrauma.Common;
using Retrotrauma.Emulator;

namespace Retrotrauma;

/// <summary>
/// The on-screen Game Boy: shell, screen, the lines under it, and the ROM picker.
///
/// It is an overlay independent of the item's HUD, added to the GUI every frame while
/// open, so it draws above the game's HUD and swallows mouse clicks meant for the world.
/// The emulator itself lives in <see cref="ConsoleSession"/> and outlives the window.
/// </summary>
internal static class ConsoleWindow
{
    /// <summary>Ignore the use button for this long after closing, so one held click cannot reopen it.</summary>
    private const double ReopenGuardSeconds = 0.4;

    /// <summary>How often the battery save and high score are flushed while playing.</summary>
    private const double FlushIntervalSeconds = 30.0;

    private const string BorderFileName = "border.png";

    public static bool IsOpen { get; private set; }

    private static ConsoleSession? _session;
    private static GameBoyAudio? _audio;

    private static Item? _item;
    private static Character? _owner;
    private static float _ownerVitality;
    private static double _closedAt = double.NegativeInfinity;
    private static double _lastFlush;

    private static bool _pickerOpen;
    private static string _status = "";
    private static KeyboardState _previousKeys;

    // ---- Presentation state -------------------------------------------------

    private static Texture2D? _screenTexture;
    private static readonly uint[] Pixels = new uint[Ppu.ScreenWidth * Ppu.ScreenHeight];
    private static ScreenColors? _colors;
    private static (DmgPalette, bool, ConsoleSession?) _colorsKey;

    private static Texture2D? _borderTexture;
    private static bool _borderLoadFailed;
    private static Rectangle _hole;

    private static GUIFrame? _root;
    private static string _layoutKey = "";
    private static Layout _layout;

    private struct Layout
    {
        public Rectangle Shell;   // where the border is drawn
        public Rectangle Screen;  // where the 160x144 picture is drawn
        public float Scale;
        public int TextTop;       // first line under the console
    }

    // ---- Lifecycle ----------------------------------------------------------

    /// <summary>
    /// True when Esc should be swallowed: the console is open, or Esc closed it a moment
    /// ago (the close happens before the game handles the same key press, which would
    /// otherwise open the pause menu).
    /// </summary>
    public static bool ShouldConsumeEscape => IsOpen || Timing.TotalTime - _closedAt < 0.2;

    public static void OnHandheldUsed(Item item, Character character)
    {
        if (IsOpen) return;
        if (Timing.TotalTime - _closedAt < ReopenGuardSeconds) return;
        Open(item, character);
    }

    private static void Open(Item item, Character character)
    {
        _item = item;
        _owner = character;
        _ownerVitality = character.Vitality;
        _previousKeys = Keyboard.GetState();
        _status = "";
        IsOpen = true;

        if (_session == null)
        {
            string? rom = RomLibrary.Resolve(RetroSettings.RomFolder, RetroSettings.LastRom.Value);
            if (rom == null || !TryStart(rom)) ShowPicker();
        }

        _pickerOpen = _session == null;
        if (!_pickerOpen) StartAudio(prime: true);

        InputLock.Hold();
        _lastFlush = Timing.TotalTime;
    }

    public static void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _pickerOpen = false;
        _item = null;
        _owner = null;
        _closedAt = Timing.TotalTime;

        _audio?.Stop();
        _session?.Flush();
        InputLock.Release();
    }

    /// <summary>Plugin unload or game exit: close, flush and free everything.</summary>
    public static void Shutdown()
    {
        Close();
        _session?.Flush();
        _session = null;

        _audio?.Dispose();
        _audio = null;

        _screenTexture?.Dispose();
        _screenTexture = null;
        _borderTexture?.Dispose();
        _borderTexture = null;
        _root = null;
        _layoutKey = "";
    }

    private static bool TryStart(string romPath)
    {
        ConsoleSession? session = ConsoleSession.TryLoad(romPath, out string error);
        if (session == null)
        {
            _status = $"Could not load {Path.GetFileName(romPath)}: {error}";
            Plugin.LogError(_status);
            return false;
        }

        _audio?.Stop();
        _session?.Flush();
        _session = session;

        RetroSettings.LastRom.Set(Path.GetFileName(romPath));
        RetroSettings.SaveQuietly();
        Plugin.Log($"Loaded {session.Title} ({session.GameBoy.Mode}) from {romPath}");
        return true;
    }

    private static void ShowPicker()
    {
        _pickerOpen = true;
        _layoutKey = ""; // rebuild with the picker
        _audio?.Stop();
    }

    private static void ChooseRom(string romPath)
    {
        if (_session != null && string.Equals(_session.RomPath, romPath, StringComparison.OrdinalIgnoreCase))
        {
            _pickerOpen = false;
        }
        else if (TryStart(romPath))
        {
            _pickerOpen = false;
        }

        _layoutKey = "";
        if (!_pickerOpen) StartAudio(prime: true);
    }

    private static void ResetConsole()
    {
        if (_session == null) return;
        _session.Reset();
        StartAudio(prime: true);
    }

    // ---- Audio ----------------------------------------------------------------

    private static float AudioGain
    {
        get
        {
            // The "default" category already carries the game's sound effects volume.
            return RetroSettings.EnableAudio.Value ? MathHelper.Clamp(RetroSettings.Volume.Value, 0f, 1f) : 0f;
        }
    }

    private static void StartAudio(bool prime)
    {
        if (_session == null) return;

        if (prime)
        {
            _session.GameBoy.Apu.Clear();
            _session.Prime(3);
        }

        if (!RetroSettings.EnableAudio.Value || GameMain.SoundManager == null || GameMain.SoundManager.Disabled)
        {
            _audio?.Stop();
            return;
        }

        try
        {
            _audio ??= new GameBoyAudio(GameMain.SoundManager);
            _audio.Start(_session.GameBoy.Apu, AudioGain);
        }
        catch (Exception e)
        {
            Plugin.LogError($"Could not start Game Boy audio: {e.Message}");
            _audio = null;
        }
    }

    // ---- Per-frame update (fixed step, before the game reads input) -------------

    public static void Update(float deltaTime)
    {
        if (!IsOpen) return;

        string? reason = CloseReason();
        if (reason != null)
        {
            Close();
            return;
        }

        InputLock.Hold();

        KeyboardState keys = Keyboard.GetState();
        bool Hit(KeySetting setting)
        {
            foreach (Keys key in setting.Keys)
            {
                if (keys.IsKeyDown(key) && !_previousKeys.IsKeyDown(key)) return true;
            }
            return false;
        }

        bool close = Hit(RetroSettings.KeyClose);
        bool reset = !_pickerOpen && Hit(RetroSettings.KeyReset);
        _previousKeys = keys;

        if (close)
        {
            // Closing the picker goes back to the game when one is loaded.
            if (_pickerOpen && _session != null)
            {
                _pickerOpen = false;
                _layoutKey = "";
                StartAudio(prime: true);
            }
            else
            {
                Close();
            }
            return;
        }

        if (reset) ResetConsole();

        if (_pickerOpen || _session == null) return;

        // Settings can change from the menu while the console is up.
        if (RetroSettings.EnableAudio.Value != (_audio?.IsRunning ?? false)) StartAudio(prime: false);
        _audio?.SetGain(AudioGain);

        _session.Advance(deltaTime, ReadButtons(keys), _audio?.IsRunning ?? false);

        if (Timing.TotalTime - _lastFlush > FlushIntervalSeconds)
        {
            _lastFlush = Timing.TotalTime;
            _session.Flush();
        }
    }

    private static JoypadButton ReadButtons(KeyboardState keys)
    {
        JoypadButton buttons = JoypadButton.None;
        if (RetroSettings.KeyUp.IsDown(keys)) buttons |= JoypadButton.Up;
        if (RetroSettings.KeyDown.IsDown(keys)) buttons |= JoypadButton.Down;
        if (RetroSettings.KeyLeft.IsDown(keys)) buttons |= JoypadButton.Left;
        if (RetroSettings.KeyRight.IsDown(keys)) buttons |= JoypadButton.Right;
        if (RetroSettings.KeyA.IsDown(keys)) buttons |= JoypadButton.A;
        if (RetroSettings.KeyB.IsDown(keys)) buttons |= JoypadButton.B;
        if (RetroSettings.KeyStart.IsDown(keys)) buttons |= JoypadButton.Start;
        if (RetroSettings.KeySelect.IsDown(keys)) buttons |= JoypadButton.Select;

        // A real d-pad cannot press opposite directions; some games misbehave if it does.
        if ((buttons & (JoypadButton.Left | JoypadButton.Right)) == (JoypadButton.Left | JoypadButton.Right))
            buttons &= ~(JoypadButton.Left | JoypadButton.Right);
        if ((buttons & (JoypadButton.Up | JoypadButton.Down)) == (JoypadButton.Up | JoypadButton.Down))
            buttons &= ~(JoypadButton.Up | JoypadButton.Down);

        return buttons;
    }

    /// <summary>Why the window must close now, or null. Taking damage, a stun, or losing the item all count.</summary>
    private static string? CloseReason()
    {
        Character? owner = _owner;
        Item? item = _item;

        if (owner == null || item == null) return "no owner";
        if (Character.Controlled != owner) return "control changed";
        if (owner.Removed || owner.IsDead || owner.IsIncapacitated) return "incapacitated";
        if (owner.Stun > 0f) return "stunned";
        if (item.Removed) return "item removed";

        bool held = false;
        foreach (Item heldItem in owner.HeldItems)
        {
            if (heldItem == item) { held = true; break; }
        }
        if (!held) return "item no longer held";

        // Any drop at all closes it; healing just raises the bar.
        float vitality = owner.Vitality;
        if (vitality < _ownerVitality - 0.01f) return "took damage";
        _ownerVitality = vitality;

        if (GameMain.GameSession == null) return "round over";
        return null;
    }

    // ---- GUI ---------------------------------------------------------------------

    /// <summary>Added to the GUI each frame from the game mode hook while a round runs.</summary>
    public static void AddToGUIUpdateList()
    {
        if (!IsOpen) return;

        EnsureBorder();
        string key = $"{GameMain.GraphicsWidth}x{GameMain.GraphicsHeight}|{RetroSettings.HeightFraction.Value}|" +
                     $"{RetroSettings.SnapToIntegerScale.Value}|{RetroSettings.ShowBorder.Value}|{_pickerOpen}|{_session?.RomPath}";
        if (_root == null || key != _layoutKey)
        {
            _layoutKey = key;
            Build();
        }

        _root?.AddToGUIUpdateList(order: 1);
    }

    private static void EnsureBorder()
    {
        if (_borderTexture != null || _borderLoadFailed) return;

        try
        {
            string path = Path.Combine(RetroSettings.Service.ContentPackage.Dir, "Content", BorderFileName);
            _borderTexture = TextureLoader.FromFile(path, compress: false);
            if (_borderTexture == null) throw new FileNotFoundException(path);

            var data = new Color[_borderTexture.Width * _borderTexture.Height];
            _borderTexture.GetData(data);
            var transparent = new bool[data.Length];
            for (int i = 0; i < data.Length; i++) transparent[i] = data[i].A < 128;

            if (BorderGeometry.TryFindScreenHole(transparent, _borderTexture.Width, _borderTexture.Height,
                    out int hx, out int hy, out int hw, out int hh))
            {
                _hole = new Rectangle(hx, hy, hw, hh);
            }
            else
            {
                Plugin.LogError("border.png has no transparent screen hole; drawing the bare screen.");
                _borderTexture.Dispose();
                _borderTexture = null;
                _borderLoadFailed = true;
            }
        }
        catch (Exception e)
        {
            Plugin.LogError($"Could not load {BorderFileName}: {e.Message}");
            _borderTexture = null;
            _borderLoadFailed = true;
        }
    }

    private static Layout ComputeLayout()
    {
        int screenW = GameMain.GraphicsWidth;
        int screenH = GameMain.GraphicsHeight;
        bool border = RetroSettings.ShowBorder.Value && _borderTexture != null;

        // Room under the console for three lines of text and a row of buttons.
        float reserve = 0.16f;
        float targetHeight = screenH * MathHelper.Clamp(RetroSettings.HeightFraction.Value, 0.3f, 1f) * (1f - reserve);

        int shellW = border ? _borderTexture!.Width : Ppu.ScreenWidth;
        int shellH = border ? _borderTexture!.Height : Ppu.ScreenHeight;

        float scale = targetHeight / shellH;
        scale = Math.Min(scale, screenW * 0.95f / shellW);
        if (RetroSettings.SnapToIntegerScale.Value) scale = Math.Max(1f, MathF.Floor(scale));

        int w = (int)MathF.Round(shellW * scale);
        int h = (int)MathF.Round(shellH * scale);

        // Centre the console plus the text block under it as one unit.
        int textBlock = (int)(screenH * reserve);
        int top = Math.Max(0, (screenH - h - textBlock) / 2);
        var shell = new Rectangle((screenW - w) / 2, top, w, h);

        Rectangle screen = border
            ? new Rectangle(
                shell.X + (int)MathF.Round(_hole.X * scale),
                shell.Y + (int)MathF.Round(_hole.Y * scale),
                (int)MathF.Round(_hole.Width * scale),
                (int)MathF.Round(_hole.Height * scale))
            : shell;

        return new Layout { Shell = shell, Screen = screen, Scale = scale, TextTop = shell.Bottom + (int)(8 * GUI.Scale) };
    }

    private static void Build()
    {
        _layout = ComputeLayout();

        _root = new GUIFrame(new RectTransform(Vector2.One, GUI.Canvas), style: null, color: Color.Transparent)
        {
            CanBeFocused = true // swallows clicks so they never reach the world behind
        };

        new GUICustomComponent(new RectTransform(Vector2.One, _root.RectTransform), DrawConsole)
        {
            CanBeFocused = false
        };

        if (_pickerOpen) BuildPicker();
        else BuildButtons();
    }

    private static void BuildButtons()
    {
        int buttonH = (int)(32 * GUI.Scale);
        int buttonW = (int)(140 * GUI.Scale);
        int gap = (int)(10 * GUI.Scale);
        int lineH = (int)GUIStyle.SmallFont.LineHeight;
        int y = _layout.TextTop + lineH * 3 + gap;

        var labels = new List<(string Text, Action OnClick)>
        {
            ("Reset", ResetConsole),
            ("Change ROM", ShowPicker),
            ("Close", Close)
        };

        int total = labels.Count * buttonW + (labels.Count - 1) * gap;
        int x = (GameMain.GraphicsWidth - total) / 2;

        foreach (var (text, onClick) in labels)
        {
            var button = new GUIButton(new RectTransform(new Point(buttonW, buttonH), _root!.RectTransform)
            {
                AbsoluteOffset = new Point(x, Math.Min(y, GameMain.GraphicsHeight - buttonH - gap))
            }, text);
            button.OnClicked = (_, _) => { onClick(); return true; };
            x += buttonW + gap;
        }
    }

    private static void BuildPicker()
    {
        int w = (int)Math.Min(GameMain.GraphicsWidth * 0.9f, 720 * GUI.Scale);
        int h = (int)Math.Min(GameMain.GraphicsHeight * 0.8f, 560 * GUI.Scale);

        var panel = new GUIFrame(new RectTransform(new Point(w, h), _root!.RectTransform, Anchor.Center));
        var content = new GUILayoutGroup(new RectTransform(new Vector2(0.92f, 0.9f), panel.RectTransform, Anchor.Center))
        {
            Stretch = true,
            RelativeSpacing = 0.02f
        };

        new GUITextBlock(new RectTransform(new Vector2(1f, 0.08f), content.RectTransform), "Choose a cartridge",
            font: GUIStyle.SubHeadingFont);

        string folder = RetroSettings.RomFolder;
        var folderLabel = new GUITextBlock(new RectTransform(new Vector2(1f, 0.04f), content.RectTransform),
            "Put your .gb / .gbc ROM files in:", font: GUIStyle.SmallFont);

        // Drawn by hand: any text that goes through a GUITextBlock is turned into a
        // LocalizedString, which converts a literal "\n" into a line break, and paths are
        // full of those (C:\Users\natha...).
        new GUICustomComponent(new RectTransform(new Vector2(1f, 0.08f), content.RectTransform),
            (spriteBatch, component) =>
            {
                // Indent by the label's own padding so the path lines up with the text around it.
                int inset = (int)folderLabel.Padding.X;
                Rectangle r = component.Rect;
                DrawPath(spriteBatch, new Rectangle(r.X + inset, r.Y, Math.Max(1, r.Width - inset * 2), r.Height), folder);
            })
        {
            CanBeFocused = false
        };

        new GUITextBlock(new RectTransform(new Vector2(1f, 0.06f), content.RectTransform),
            "Roblox DOORS: Game Boy Edition ROMs are provided by NanoBunTV for your enjoyment, licensed under GNU GPL-3.0.",
            wrap: true, font: GUIStyle.SmallFont);

        var list = new GUIListBox(new RectTransform(new Vector2(1f, 0.55f), content.RectTransform));
        List<string> roms = RomLibrary.Find(folder);
        foreach (string rom in roms)
        {
            bool current = _session != null && string.Equals(_session.RomPath, rom, StringComparison.OrdinalIgnoreCase);
            new GUITextBlock(new RectTransform(new Vector2(1f, 0f), list.Content.RectTransform) { MinSize = new Point(0, (int)(30 * GUI.Scale)) },
                (current ? "> " : "  ") + RomLibrary.DisplayName(rom))
            {
                UserData = rom
            };
        }
        if (roms.Count == 0)
        {
            new GUITextBlock(new RectTransform(new Vector2(1f, 0f), list.Content.RectTransform) { MinSize = new Point(0, (int)(60 * GUI.Scale)) },
                "No ROMs found yet. Copy a .gb or .gbc file into the folder above, then press Refresh.", wrap: true)
            {
                CanBeFocused = false
            };
        }
        list.OnSelected = (_, data) =>
        {
            if (data is string path) ChooseRom(path);
            return true;
        };

        if (!string.IsNullOrEmpty(_status))
        {
            new GUITextBlock(new RectTransform(new Vector2(1f, 0.08f), content.RectTransform), _status,
                textColor: GUIStyle.Red, wrap: true, font: GUIStyle.SmallFont);
        }

        var buttons = new GUILayoutGroup(new RectTransform(new Vector2(1f, 0.1f), content.RectTransform), isHorizontal: true)
        {
            Stretch = true,
            RelativeSpacing = 0.03f
        };

        new GUIButton(new RectTransform(new Vector2(0.33f, 1f), buttons.RectTransform), "Open folder")
        {
            OnClicked = (_, _) =>
            {
                try { ToolBox.OpenFileWithShell(folder); }
                catch (Exception e) { _status = $"Could not open the folder: {e.Message}"; _layoutKey = ""; }
                return true;
            }
        };
        new GUIButton(new RectTransform(new Vector2(0.33f, 1f), buttons.RectTransform), "Refresh")
        {
            OnClicked = (_, _) => { _layoutKey = ""; return true; }
        };
        new GUIButton(new RectTransform(new Vector2(0.33f, 1f), buttons.RectTransform), _session != null ? "Back" : "Close")
        {
            OnClicked = (_, _) =>
            {
                if (_session != null)
                {
                    _pickerOpen = false;
                    _layoutKey = "";
                    StartAudio(prime: true);
                }
                else
                {
                    Close();
                }
                return true;
            }
        };
    }

    // ---- Drawing -------------------------------------------------------------------

    private static void DrawConsole(SpriteBatch spriteBatch, GUICustomComponent component)
    {
        int w = GameMain.GraphicsWidth;
        int h = GameMain.GraphicsHeight;

        float dim = MathHelper.Clamp(RetroSettings.BackgroundDim.Value, 0f, 1f);
        if (dim > 0f) GUI.DrawRectangle(spriteBatch, new Rectangle(0, 0, w, h), Color.Black * dim, isFilled: true);

        if (_pickerOpen) return;

        UploadFrame();

        // Point sampling so both shell and screen keep hard pixel edges at any scale.
        spriteBatch.End();
        spriteBatch.Begin(SpriteSortMode.Deferred, null, SamplerState.PointClamp, null, GameMain.ScissorTestEnable);

        if (_screenTexture != null) spriteBatch.Draw(_screenTexture, _layout.Screen, Color.White);
        if (RetroSettings.ShowBorder.Value && _borderTexture != null) spriteBatch.Draw(_borderTexture, _layout.Shell, Color.White);

        spriteBatch.End();
        spriteBatch.Begin(SpriteSortMode.Deferred, null, GUI.SamplerState, null, GameMain.ScissorTestEnable);

        DrawText(spriteBatch);
    }

    private static void DrawText(SpriteBatch spriteBatch)
    {
        if (_session == null) return;

        GUIFont font = GUIStyle.SmallFont;
        int lineH = (int)font.LineHeight;
        int y = _layout.TextTop;

        string title = _session.Title;
        if (_session.TracksHighScore) title += $"     High score: {_session.HighScore}";
        DrawCentered(spriteBatch, font, title, y, Color.White);
        y += lineH;

        DrawCentered(spriteBatch, font, RetroSettings.ControlsSummary(), y, Color.LightGray);
    }

    /// <summary>
    /// Draws a file system path verbatim, wrapping only after a folder separator. Uses the
    /// font's string overload, which skips the LocalizedString escape handling.
    /// </summary>
    private static void DrawPath(SpriteBatch spriteBatch, Rectangle area, string path)
    {
        GUIFont font = GUIStyle.SmallFont;
        float lineHeight = font.LineHeight;

        // Segments keep their trailing separator so a wrapped line ends with "\".
        var segments = new List<string>();
        int start = 0;
        for (int i = 0; i < path.Length; i++)
        {
            if (path[i] != '\\' && path[i] != '/') continue;
            segments.Add(path.Substring(start, i - start + 1));
            start = i + 1;
        }
        if (start < path.Length) segments.Add(path.Substring(start));

        // A segment never contains a separator, so measuring it can't hit the "\n" escape.
        static float Width(GUIFont f, string s) => f.MeasureString(s.Replace("\\", "|")).X;

        float y = area.Y;
        string line = "";
        float lineWidth = 0f;
        foreach (string segment in segments)
        {
            float w = Width(font, segment);
            if (line.Length > 0 && lineWidth + w > area.Width)
            {
                font.DrawString(spriteBatch, line, new Vector2(area.X, y), GUIStyle.TextColorNormal);
                y += lineHeight;
                line = "";
                lineWidth = 0f;
            }
            line += segment;
            lineWidth += w;
        }
        if (line.Length > 0) font.DrawString(spriteBatch, line, new Vector2(area.X, y), GUIStyle.TextColorNormal);
    }

    private static void DrawCentered(SpriteBatch spriteBatch, GUIFont font, string text, int y, Color color)
    {
        Vector2 size = font.MeasureString(text);
        var pos = new Vector2((int)((GameMain.GraphicsWidth - size.X) / 2), y);
        GUI.DrawString(spriteBatch, pos, text, color, Color.Black * 0.6f, 4, font);
    }

    /// <summary>Converts the latest emulator frame to RGBA and uploads it, only when it changed.</summary>
    private static void UploadFrame()
    {
        if (_session == null) return;

        _screenTexture ??= new Texture2D(GameMain.Instance.GraphicsDevice, Ppu.ScreenWidth, Ppu.ScreenHeight, false, SurfaceFormat.Color);

        var key = (RetroSettings.CurrentPalette, RetroSettings.ColorCorrection.Value, _session);
        if (_colors == null || _colorsKey != key)
        {
            _colors = new ScreenColors(key.Item1, key.Item2, _session.GameBoy.Cartridge);
            _colorsKey = key;
            _session.FrameDirty = true;
        }

        if (!_session.FrameDirty) return;
        _session.FrameDirty = false;

        _colors.Convert(_session.GameBoy, Pixels);
        _screenTexture.SetData(Pixels);
    }
}
