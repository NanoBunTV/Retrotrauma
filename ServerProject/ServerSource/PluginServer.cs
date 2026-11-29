namespace Retrotrauma;

public partial class Plugin
{
    public partial void InitProjectSpecific()
    {
        // Nothing to do on the server: the console only ever runs on the player's own machine.
    }

    public partial void DisposeProjectSpecific()
    {
    }
}
