using Barotrauma;
using Barotrauma.Items.Components;

namespace Retrotrauma;

/// <summary>
/// The Game Boy item's behaviour: using it while it is held opens the console window.
///
/// It never reports itself as used, so there is no OnUse status effect, no sound and no
/// network event -- the game runs entirely on the local player's machine. On the server
/// the component exists only so the item definition loads.
/// </summary>
public sealed class RetroHandheld : ItemComponent
{
    public RetroHandheld(Item item, ContentXElement element) : base(item, element)
    {
    }

    public override bool Use(float deltaTime, Character? character = null)
    {
#if CLIENT
        if (character != null && character == Character.Controlled)
        {
            ConsoleWindow.OnHandheldUsed(item, character);
        }
#endif
        return false;
    }
}
