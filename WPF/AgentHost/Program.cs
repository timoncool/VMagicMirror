using Baku.VMagicMirrorConfig;
using Baku.VMagicMirrorConfig.Test;
using System;
using System.Threading.Tasks;
using System.Windows.Threading;

// Separate, bounded test process. No App or windows. See IsolatedAgent.
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 2 || args[0] is not ("inspect" or "control" or "edit") ||
            !ushort.TryParse(args[1], out var port) || port is 0 or 47800 or 47801)
        {
            Console.Error.WriteLine("Usage: VMagicMirrorAgentHost (inspect|control|edit) NON_DEFAULT_PORT");
            return 2;
        }

        var dispatcher = Dispatcher.CurrentDispatcher;
        using var fixture = args[0] == "edit"
            ? new IsolatedAgent("motion,dialogs,bindings,ui,updates,resets,devices,network", (_, _) => Task.FromResult(true))
            : new IsolatedAgent();
        using var agent = new WpfAgent(port, args[0] == "inspect", fixture.Catalog, dispatcher);
        agent.Start();
        Console.WriteLine($"ready: isolated WPF test host, simulated IPC, {args[0]}, port {port}");
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); };
        _ = Task.Run(async () =>
        {
            await Task.WhenAny(Task.Run(Console.ReadLine), Task.Delay(TimeSpan.FromMinutes(10)));
            dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
        });
        Dispatcher.Run();
        return 0;
    }
}
