namespace Baku.VMagicMirror
{
    public class VRMPreviewLanguage
    {
        public const string Japanese = nameof(Japanese);
        public const string English = nameof(English);
        public const string Russian = nameof(Russian);
        
        public string Language { get; private set; } = Japanese;

        public VRMPreviewLanguage(IMessageReceiver receiver)
        {
            receiver.AssignCommandHandler(
                VmmCommands.Language,
                message => Language = message.GetStringValue() switch
                {
                    Japanese => Japanese,
                    Russian => Russian,
                    _ => English,
                }
            );
        }

    }
}
