using System;
using MemoryPack;
using KSA.Networking;
using KSA.Networking.Messages;

namespace KSA.Multiplayer.DedicatedServer
{
    [MemoryPackable]
    public partial class CompanyStateMessage : GameMessage
    {
        public const byte MESSAGE_ID = 210;
        [MemoryPackOrder(0)] public bool Success { get; set; }
        [MemoryPackOrder(1)] public string Message { get; set; } = string.Empty;
        [MemoryPackOrder(2)] public string CurrentCompanyId { get; set; } = string.Empty;
        [MemoryPackOrder(3)] public string CurrentCompanyName { get; set; } = string.Empty;
        [MemoryPackOrder(4)] public bool IsOwner { get; set; }
        [MemoryPackOrder(5)] public bool IsSolo { get; set; }
        [MemoryPackOrder(6)] public string[] CompanyIds { get; set; } = Array.Empty<string>();
        [MemoryPackOrder(7)] public string[] CompanyNames { get; set; } = Array.Empty<string>();
        [MemoryPackOrder(8)] public string[] CompanyOwners { get; set; } = Array.Empty<string>();
        [MemoryPackOrder(9)] public int[] CompanyMemberCounts { get; set; } = Array.Empty<int>();
        [MemoryPackOrder(10)] public string[] MemberNames { get; set; } = Array.Empty<string>();
        [MemoryPackOrder(11)] public string[] MemberCompanyIds { get; set; } = Array.Empty<string>();

        [MemoryPackConstructor]
        public CompanyStateMessage() : base((GameMessageId)MESSAGE_ID) { }

        public override void Execute() { }
    }
}
