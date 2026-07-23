using System;
using MemoryPack;
using KSA.Networking;
using KSA.Networking.Messages;

namespace KSA.Multiplayer.DedicatedServer
{
    [MemoryPackable]
    public partial class PlayerRosterMessage : GameMessage
    {
        public const byte MESSAGE_ID = 212;
        [MemoryPackOrder(0)] public string[] PlayerNames { get; set; } = Array.Empty<string>();

        [MemoryPackConstructor]
        public PlayerRosterMessage() : base((GameMessageId)MESSAGE_ID) { }

        public PlayerRosterMessage(string[] playerNames)
            : base((GameMessageId)MESSAGE_ID) => PlayerNames = playerNames;

        public override void Execute() { }
    }
}
