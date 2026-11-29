using System;
using Barotrauma;
using Barotrauma.Plugins;

namespace Retrotrauma;

public partial class Plugin
{
    private static readonly ISimpleHookService HookService = PluginServiceProvider.GetService<ISimpleHookService>();

    public partial void InitProjectSpecific()
    {
        RetroSettings.Register();
        InputLock.Install();

        // The homebrew ROMs that ship with the mod (Roblox DOORS: Game Boy Edition).
        string bundled = System.IO.Path.Combine(RetroSettings.Service.ContentPackage.Dir, "Content", "ROMs");
        foreach (string name in Common.BundledRoms.Install(bundled, RetroSettings.RomFolder, LogError))
        {
            Log($"Installed bundled ROM {name}");
        }

        // Boot ROMs (SameBoy's open-source ones) for the start-up logo and chime.
        string biosFolder = System.IO.Path.Combine(RetroSettings.RomFolder, Common.BundledRoms.BiosFolderName);
        foreach (string name in Common.BundledRoms.Install(System.IO.Path.Combine(bundled, Common.BundledRoms.BiosFolderName),
                     biosFolder, LogError, Common.BundledRoms.IsBootRom))
        {
            Log($"Installed boot ROM {name}");
        }

        HookService.RegisterHook<PluginOnPreUpdateDelegate>(OnPreUpdate);
        HookService.RegisterHook<PluginGameModeAddToGUIUpdateListDelegate>(OnAddToGUIUpdateList);
        HookService.RegisterHook<PluginHandleEscapeKeyDelegate>(OnEscape);
        HookService.RegisterHook<PluginRoundEndedDelegate>(OnRoundEnded);

        Log($"ROM folder: {RetroSettings.RomFolder}");
    }

    public partial void DisposeProjectSpecific()
    {
        // Hooks are released by the plugin loader; only our own state needs tearing down.
        ConsoleWindow.Shutdown();
        InputLock.Uninstall();
    }

    private static void OnPreUpdate(float deltaTime)
    {
        try
        {
            ConsoleWindow.Update(deltaTime);
        }
        catch (Exception e)
        {
            // Never leave the player locked out of their character.
            LogError($"Console update failed, closing it: {e}");
            ConsoleWindow.Close();
        }
    }

    private static void OnAddToGUIUpdateList(GameMode mode)
    {
        try
        {
            ConsoleWindow.AddToGUIUpdateList();
        }
        catch (Exception e)
        {
            LogError($"Console GUI failed, closing it: {e}");
            ConsoleWindow.Close();
        }
    }

    /// <summary>Esc closes the console rather than opening the pause menu.</summary>
    private static bool OnEscape()
    {
        if (!ConsoleWindow.ShouldConsumeEscape) return false;
        ConsoleWindow.Close();
        return true;
    }

    private static void OnRoundEnded(GameSession session) => ConsoleWindow.Close();
}
