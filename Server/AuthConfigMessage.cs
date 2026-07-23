using MemoryPack;
using KSA.Networking;
using KSA.Networking.Messages;

namespace KSA.Multiplayer.DedicatedServer
{
    [MemoryPackable]
    public partial class AuthConfigMessage : GameMessage
    {
        public const byte MESSAGE_ID = 207;
        [MemoryPackOrder(0)] public bool Required { get; set; }
        [MemoryPackOrder(1)] public string Issuer { get; set; } = string.Empty;
        [MemoryPackOrder(2)] public string ClientId { get; set; } = string.Empty;
        [MemoryPackOrder(3)] public string DisplayName { get; set; } = "Browser login";

        [MemoryPackConstructor]
        public AuthConfigMessage() : base((GameMessageId)MESSAGE_ID) { }

        public AuthConfigMessage(bool required, string issuer, string clientId, string displayName)
            : base((GameMessageId)MESSAGE_ID)
        {
            Required = required;
            Issuer = issuer;
            ClientId = clientId;
            DisplayName = displayName;
        }

        public override void Execute() { }
    }
}
