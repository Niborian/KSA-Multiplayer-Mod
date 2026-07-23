using MemoryPack;
using ClientMessages = KSA.Mods.Multiplayer.Messages;
using ServerMessages = KSA.Multiplayer.DedicatedServer;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var authBytes = MemoryPackSerializer.Serialize(new ClientMessages.AuthStatusMessage
{
    Success = true,
    PlayerName = "Pilot",
    Message = "Ready"
});
var serverAuth = MemoryPackSerializer.Deserialize<ServerMessages.AuthStatusMessage>(authBytes);
Assert(serverAuth?.PlayerName == "Pilot" && serverAuth.Success,
    "AuthStatus protocol schema differs between client and server.");

var rosterBytes = MemoryPackSerializer.Serialize(new ServerMessages.PlayerRosterMessage(
    new[] { "Pilot", "Friend" }));
var clientRoster =
    MemoryPackSerializer.Deserialize<ClientMessages.PlayerRosterMessage>(rosterBytes);
Assert(clientRoster?.PlayerNames.SequenceEqual(new[] { "Pilot", "Friend" }) == true,
    "PlayerRoster protocol schema differs between server and client.");

var stateBytes = MemoryPackSerializer.Serialize(new ClientMessages.VehicleStateMessage
{
    VehicleId = "ship-1",
    OwnerPlayerName = "Pilot",
    ParentBodyId = "Earth",
    StateTimeSeconds = 42,
    PositionCciX = 1,
    PositionCciY = 2,
    PositionCciZ = 3,
    SequenceNumber = 7
});
var serverState = MemoryPackSerializer.Deserialize<ServerMessages.VehicleStateMessage>(stateBytes);
Assert(serverState?.VehicleId == "ship-1" &&
       serverState.OwnerPlayerName == "Pilot" &&
       serverState.SequenceNumber == 7,
    "VehicleState protocol schema differs between client and server.");

var movementQueue = new KSA.Mods.Multiplayer.PositionUpdateQueue();
for (int i = 1; i <= 10; i++)
{
    movementQueue.Enqueue(new ClientMessages.VehicleStateMessage
    {
        VehicleId = "ship-1",
        OwnerPlayerName = "Pilot",
        StateTimeSeconds = i
    });
}
Assert(movementQueue.Count <= 4,
    "Nearby movement queue retained too many stale snapshots.");
Assert(movementQueue.TryDequeueLatest(out var newestMovement) &&
       newestMovement?.GameTimeStamp == 10 &&
       movementQueue.Count == 0,
    "Nearby movement queue did not coalesce to the newest snapshot.");

var designBytes = MemoryPackSerializer.Serialize(new ClientMessages.VehicleDesignSyncMessage
{
    VehicleId = "ship-1",
    OwnerPlayerName = "Pilot",
    TemplateId = "Rocket",
    SequenceNumber = 8,
    CompressedDesignXml = new byte[] { 1, 2, 3, 4 }
});
var serverDesign =
    MemoryPackSerializer.Deserialize<ServerMessages.VehicleDesignSyncMessage>(designBytes);
Assert(serverDesign?.CompressedDesignXml.SequenceEqual(new byte[] { 1, 2, 3, 4 }) == true,
    "Vehicle design payload differs between client and server.");

var companyBytes = MemoryPackSerializer.Serialize(new ServerMessages.CompanyStateMessage
{
    Success = true,
    CurrentCompanyId = "company:1",
    CurrentCompanyName = "Luna",
    CompanyIds = new[] { "company:1" },
    CompanyNames = new[] { "Luna" },
    CompanyOwners = new[] { "Pilot" },
    CompanyMemberCounts = new[] { 2 },
    MemberNames = new[] { "Pilot", "Friend" },
    MemberCompanyIds = new[] { "company:1", "company:1" }
});
var clientCompany =
    MemoryPackSerializer.Deserialize<ClientMessages.CompanyStateMessage>(companyBytes);
Assert(clientCompany?.CurrentCompanyName == "Luna" &&
       clientCompany.MemberNames.Length == 2,
    "CompanyState protocol schema differs between server and client.");

var world = new ServerMessages.WorldStateStore();
world.SetDesign("Pilot", "ship-a", new byte[] { 202, 1 });
world.SetState("Pilot", "ship-a", new byte[] { 200, 2 });
world.SetDesign("Friend", "ship-b", new byte[] { 202, 3 });
var lateJoinSnapshot = world.GetSnapshotPackets(
    "LateJoiner", out int designs, out int states);
Assert(designs == 2 && states == 1 && lateJoinSnapshot.Count == 3,
    "Late joiners did not receive every cached design and state.");
var ownerSnapshot = world.GetSnapshotPackets(
    "Pilot", out designs, out states);
Assert(designs == 1 && states == 0 && ownerSnapshot.Count == 1,
    "A reconnecting owner received duplicate copies of their own vessels.");
Assert(world.Remove("Pilot", "ship-a"), "Vessel removal was not accepted.");
world.GetSnapshotPackets("LateJoiner", out designs, out states);
Assert(designs == 1 && states == 0,
    "Removed vessel remained in the authoritative world snapshot.");

string registryPath = Path.Combine(
    Path.GetTempPath(), $"ksa-companies-{Guid.NewGuid():N}.json");
try
{
    var registry = new ServerMessages.CompanyRegistry(registryPath);
    Assert(registry.EnsurePlayer("Pilot").IsSolo,
        "New players must start as a solo company.");
    Assert(registry.Create("Pilot", "Luna").Success,
        "Company creation failed.");
    Assert(registry.Join("Pilot", "Luna").Success &&
           registry.GetForPlayer("Pilot").Name == "Luna",
        "Joining the current company corrupted membership.");
    Assert(registry.Join("Friend", "Luna").Success,
        "Company join failed.");
    Assert(registry.GetForPlayer("Friend").Name == "Luna",
        "Joined member was not persisted in the company.");
    Assert(registry.GoSolo("Friend").Success &&
           registry.GetForPlayer("Friend").IsSolo,
        "Leaving a company did not restore a solo company.");

    var reloaded = new ServerMessages.CompanyRegistry(registryPath);
    Assert(reloaded.GetForPlayer("Pilot").Name == "Luna",
        "Company registry did not persist.");
}
finally
{
    if (File.Exists(registryPath)) File.Delete(registryPath);
}

Console.WriteLine("Protocol and company lifecycle tests passed.");
