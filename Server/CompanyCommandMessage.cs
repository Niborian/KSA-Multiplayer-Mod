using MemoryPack;
using KSA.Networking;
using KSA.Networking.Messages;

namespace KSA.Multiplayer.DedicatedServer
{
    [MemoryPackable]
    public partial class CompanyCommandMessage : GameMessage
    {
        public const byte MESSAGE_ID = 209;
        public const byte Refresh = 0;
        public const byte Create = 1;
        public const byte Join = 2;
        public const byte Leave = 3;
        public const byte Solo = 4;

        [MemoryPackOrder(0)] public byte Action { get; set; }
        [MemoryPackOrder(1)] public string Value { get; set; } = string.Empty;

        [MemoryPackConstructor]
        public CompanyCommandMessage() : base((GameMessageId)MESSAGE_ID) { }

        public override void Execute() { }
    }
}
