using Barotrauma;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework;

namespace Retrotrauma;

/// <summary>
/// Retrotrauma's entry point. The shared half only registers the item component, which
/// has to exist on the server too so the item loads there. Everything the player sees and
/// hears is client-side (see PluginClient.cs).
/// </summary>
public partial class Plugin : IBarotraumaPlugin
{
    public static readonly IDebugConsole DebugConsole = PluginServiceProvider.GetService<IDebugConsole>();
    public static readonly IItemComponentRegistrar ItemComponentRegistrar = PluginServiceProvider.GetService<IItemComponentRegistrar>();

    public void Init()
    {
        ItemComponentRegistrar.RegisterItemComponent<RetroHandheld>();
        InitProjectSpecific();
    }

    public partial void InitProjectSpecific();

    public partial void DisposeProjectSpecific();

    public void OnContentLoaded()
    {
    }

    public void Dispose()
    {
        DisposeProjectSpecific();
    }

    public static void Log(string message) => DebugConsole.NewMessage($"[Retrotrauma] {message}", Color.LightGreen);

    public static void LogError(string message) => DebugConsole.NewMessage($"[Retrotrauma] {message}", Color.Red);
}
