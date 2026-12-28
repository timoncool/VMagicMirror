// Compile the real dispatcher without depending on Unity or the R3 binding helpers.
namespace UnityEngine
{
    internal static class Debug
    {
        public static void Log(object message) => throw new InvalidOperationException("Unexpected IPC logging.");
    }
}

namespace Baku.VMagicMirror
{
    public interface IMessageReceiver
    {
        void AssignCommandHandler(VmmCommands command, Action<ReceivedCommand> handler);
        void AssignQueryHandler(VmmCommands command, Action<ReceivedQuery> handler);
    }
    public interface IMessageDispatcher
    {
        void ReceiveCommand(ReceivedCommand command);
    }
}
