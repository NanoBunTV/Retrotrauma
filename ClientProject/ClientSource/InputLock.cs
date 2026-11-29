using System;
using System.Reflection;
using Barotrauma;
using Barotrauma.Plugins;
using HarmonyLib;
using EventInput;
using Microsoft.Xna.Framework.Input;

namespace Retrotrauma;

/// <summary>
/// Takes the keyboard while the console is open. Three layers, because the game reads
/// keys by several routes:
///
/// - <see cref="Character.DisableControls"/>, set every frame, which the game itself uses
///   for terminals and the circuit box. It stops the character moving and using items.
///   The game clears it after each frame, so it fails open by design.
/// - A keyboard "subscriber", the same thing a focused text box is. Most HUD hotkeys
///   (health window, chat, the hotbar) already stand down while one is set.
/// - Harmony prefixes on <see cref="PlayerInput"/>'s keybind queries (by
///   <see cref="InputType"/>, and the inventory hotkeys), for everything else, including
///   other mods. Each is applied on its own, so a game update that renames one costs only
///   that input path, and every failure is logged by name.
///
/// The emulator reads raw keys (<c>Keyboard.GetState()</c>), which none of this touches.
/// </summary>
internal static class InputLock
{
    /// <summary>The single switch the patches test. A static bool, so a closed console costs nothing.</summary>
    public static bool Active { get; private set; }

    private static readonly KeyboardSink Sink = new KeyboardSink();
    private static Harmony? _harmony;

    public static void Install()
    {
        try
        {
            _harmony = PluginServiceProvider.GetService<IHarmonyProvider>().GetHarmony();
        }
        catch (Exception e)
        {
            Plugin.LogError($"Input lock: no Harmony instance ({e.Message}); hotkeys stay live while playing.");
            return;
        }

        Patch(nameof(PlayerInput.KeyHit), new[] { typeof(InputType) }, nameof(BlockTrue));
        Patch(nameof(PlayerInput.KeyDown), new[] { typeof(InputType) }, nameof(BlockTrue));
        Patch(nameof(PlayerInput.KeyUp), new[] { typeof(InputType) }, nameof(BlockFalse));
        Patch(nameof(PlayerInput.InventoryKeyHit), new[] { typeof(int) }, nameof(BlockTrue));
    }

    public static void Uninstall()
    {
        Release();
        try { _harmony?.UnpatchSelf(); }
        catch (Exception e) { Plugin.LogError($"Could not remove input patches: {e.Message}"); }
        _harmony = null;
    }

    /// <summary>Called every frame while the console is open, before the game reads input.</summary>
    public static void Hold()
    {
        Active = true;
        Character.DisableControls = true;
        if (GUI.KeyboardDispatcher.Subscriber != Sink) GUI.KeyboardDispatcher.Subscriber = Sink;
    }

    public static void Release()
    {
        Active = false;
        if (GUI.KeyboardDispatcher.Subscriber == Sink) GUI.KeyboardDispatcher.Subscriber = null;
    }

    private static void Patch(string method, Type[] arguments, string prefix)
    {
        try
        {
            MethodInfo? target = AccessTools.Method(typeof(PlayerInput), method, arguments);
            if (target == null)
            {
                Plugin.LogError($"Input lock: PlayerInput.{method} not found; that input path stays live while playing.");
                return;
            }
            _harmony!.Patch(target, prefix: new HarmonyMethod(typeof(InputLock), prefix));
        }
        catch (Exception e)
        {
            Plugin.LogError($"Input lock: could not patch PlayerInput.{method}: {e.Message}");
        }
    }

    /// <summary>"Is this key pressed?" queries answer no.</summary>
    private static bool BlockTrue(ref bool __result)
    {
        if (!Active) return true;
        __result = false;
        return false;
    }

    /// <summary>"Is this key released?" queries answer yes.</summary>
    private static bool BlockFalse(ref bool __result)
    {
        if (!Active) return true;
        __result = true;
        return false;
    }

    /// <summary>Swallows typed text so it goes nowhere while the console has the keyboard.</summary>
    private sealed class KeyboardSink : IKeyboardSubscriber
    {
        public bool Selected { get; set; }
        public void ReceiveTextInput(char inputChar) { }
        public void ReceiveTextInput(string text) { }
        public void ReceiveCommandInput(char command) { }
        public void ReceiveSpecialInput(Keys key) { }
        public void ReceiveEditingInput(string text, int start, int length) { }
    }
}
