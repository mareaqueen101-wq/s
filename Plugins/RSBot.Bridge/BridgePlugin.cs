using System;
using System.Threading;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Plugins;

namespace RSBot.Bridge;

public sealed class BridgePlugin : IPlugin
{
    private BridgeServer _server;

    public string InternalName => "RSBot.Bridge";

    public void Initialize()
    {
        try
        {
            var context = SynchronizationContext.Current;
            _server = new BridgeServer(context is WindowsFormsSynchronizationContext ? context : null);
            _server.Start();
        }
        catch (Exception ex)
        {
            _server?.Dispose();
            _server = null;
            Log.Error($"[RSBot.Bridge] Could not start local bridge: {ex.Message}");
        }
    }

    public void OnLoadCharacter()
    {
        _server?.PublishSnapshot();
    }
}
