using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using KSA;
using Brutal.Numerics;
using KSA.Mods.Multiplayer.Messages;

namespace KSA.Mods.Multiplayer
{
    /// <summary>
    /// Renders remote player vehicles using LMP-style interpolation.
    /// 
    /// Architecture (modeled after Luna Multiplayer):
    /// 1. Incoming position updates are queued in PositionUpdateQueue
    /// 2. VesselPositionUpdate holds current + target state for interpolation
    /// 3. Each frame, we interpolate between current and target positions
    /// 4. When interpolation finishes, we dequeue the next target
    /// 
    /// KSA-specific adaptations:
    /// - Uses Orbit.CreateFromStateCci() for orbit creation
    /// - Handles KSA situations (Freefall, Maneuvering, etc.)
    /// - Remote vehicles are "immortal" (excluded from physics simulation)
    /// </summary>
    public class RemoteVehicleRenderer
    {
        private readonly EventSyncManager _syncManager;
        
        /// <summary>Remote vehicle objects by key (PlayerName_VehicleId)</summary>
        private readonly Dictionary<string, Vehicle> _remoteVehicles;
        
        /// <summary>Current position updates being interpolated</summary>
        private readonly ConcurrentDictionary<string, VesselPositionUpdate> _currentUpdates;
        
        /// <summary>Track templates we've already warned about (to avoid spam)</summary>
        private readonly HashSet<string> _warnedMissingTemplates;
        
        /// <summary>Flag indicating we're creating a remote KittenEva (for Harmony patch)</summary>
        public static bool _creatingRemoteKittenEva = false;
        
        /// <summary>Existing renderable to inject into remote KittenEva</summary>
        public static object? _existingRenderableForRemote = null;
        
        private const string LogName = "Renderer";
        private int _updateCounter = 0;
        
        private static readonly PropertyInfo? Body2CceProperty = typeof(Vehicle).GetProperty("Body2Cce");
        
        private SubspaceManager? _subspaceManager;
        
        public int RemoteVehicleCount => _remoteVehicles.Count;
        
        public void SetSubspaceManager(SubspaceManager? manager)
        {
            _subspaceManager = manager;
        }
        
        public RemoteVehicleRenderer(EventSyncManager syncManager)
        {
            _syncManager = syncManager;
            _remoteVehicles = new Dictionary<string, Vehicle>();
            _currentUpdates = new ConcurrentDictionary<string, VesselPositionUpdate>();
            _warnedMissingTemplates = new HashSet<string>();
            Log("RemoteVehicleRenderer initialized (LMP-style interpolation)");
        }
        
        private static void Log(string msg) => ModLogger.Log(LogName, msg);
        
        public Vehicle? GetRemoteVehicle(string key)
        {
            return _remoteVehicles.TryGetValue(key, out var vehicle) ? vehicle : null;
        }

        public Vehicle? ClaimRemoteVehicleCopy(string key)
        {
            if (!_remoteVehicles.Remove(key, out Vehicle? vehicle))
                return null;

            _currentUpdates.TryRemove(key, out _);
            PositionUpdateQueue.RemoveQueue(key);
            _syncManager.ClaimRemoteVehicleCopy(key);
            VehiclePatches.UnregisterRemoteVehicle(vehicle);
            Log($"Shared ship cloned for local control: {key} -> {vehicle.Id}");
            return vehicle;
        }

        /// <summary>
        /// Called every frame to update remote vehicles
        /// </summary>
        public void Update(double deltaTime)
        {
            if (!MultiplayerSettings.Current.EnableVesselSync || Universe.CurrentSystem == null)
                return;
            
            var remoteData = _syncManager.GetRemoteVehicles();
            
            // Create new vehicles and ensure queues exist
            foreach (var kvp in remoteData)
            {
                string key = kvp.Key;
                var data = kvp.Value;
                
                if (!_remoteVehicles.ContainsKey(key))
                {
                    if (data.HasCurrentState && !string.IsNullOrEmpty(data.TemplateId))
                    {
                        CreateRemoteVehicle(key, data);
                    }
                }
            }
            
            // Apply interpolated updates to all remote vehicles
            ApplyInterpolatedUpdates();
            
            // Remove vehicles that are no longer in remote data
            var keysToRemove = new List<string>();
            foreach (var key in _remoteVehicles.Keys)
            {
                if (!remoteData.ContainsKey(key))
                    keysToRemove.Add(key);
            }
            
            foreach (var key in keysToRemove)
                DestroyRemoteVehicle(key);
        }

        /// <summary>
        /// Apply interpolated updates to all remote vehicles.
        /// This is the core LMP-style update loop.
        /// </summary>
        private void ApplyInterpolatedUpdates()
        {
            foreach (var kvp in _currentUpdates)
            {
                var update = kvp.Value;
                
                if (update.Vessel == null)
                {
                    // Try to get vehicle reference
                    if (_remoteVehicles.TryGetValue(kvp.Key, out var vehicle))
                    {
                        update.Vessel = vehicle;
                    }
                    else
                    {
                        continue;
                    }
                }
                
                // Apply interpolated position
                update.ApplyInterpolatedUpdate(_subspaceManager!);
            }
            
            // Periodic logging
            _updateCounter++;
            if (_updateCounter % 300 == 0)
            {
                foreach (var kvp in _currentUpdates)
                {
                    var update = kvp.Value;
                    var queue = PositionUpdateQueue.GetQueue(kvp.Key);
                    int queueSize = queue?.Count ?? 0;
                    
                    Log($"INTERPOLATION [{kvp.Key}]: Frame={update.CurrentFrame:F0}/{update.NumFrames}, " +
                        $"Lerp={update.LerpPercentage:P0}, Queue={queueSize}, Sit={update.Situation}");
                }
            }
        }

        /// <summary>
        /// Handle incoming position update - queue it for interpolation
        /// </summary>
        public void OnVehicleStateReceived(VehicleStateMessage msg)
        {
            string key = $"{msg.OwnerPlayerName}_{msg.VehicleId}";
            
            // Ensure queue exists
            var queue = PositionUpdateQueue.GetOrCreateQueue(key);
            queue.Enqueue(msg);
            
            // Ensure current update exists
            if (!_currentUpdates.ContainsKey(key))
            {
                _currentUpdates[key] = new VesselPositionUpdate(msg);
            }
        }

        private void CreateRemoteVehicle(string key, EventSyncManager.RemoteVehicleData data)
        {
            Log($"CreateRemoteVehicle CALLED for key={key}, vehicleId={data.VehicleId}, template={data.TemplateId}");
            
            if (Universe.CurrentSystem == null || string.IsNullOrEmpty(data.TemplateId))
            {
                Log($"Skip {key}: no system or template");
                return;
            }
            
            string playerName = data.OwnerName;
            string vehicleId = $"MP_{data.OwnerName}_{data.VehicleId}";
            
            // Check if vehicle already exists in Universe (from a previous failed creation attempt)
            var existingAstro = Universe.CurrentSystem.Get(vehicleId);
            if (existingAstro != null)
            {
                if (existingAstro is Vehicle existingVehicle)
                {
                    Log($"Recovering existing Universe vehicle {vehicleId}");
                    VehiclePatches.RegisterRemoteVehicle(existingVehicle, data.OwnerName, key);
                    _remoteVehicles[key] = existingVehicle;
                    AttachInterpolationState(key, data, existingVehicle);
                }
                else
                {
                    Log($"Universe id collision for non-vehicle {vehicleId}");
                }
                return;
            }
            
            string parentId = string.IsNullOrEmpty(data.ParentBodyId) ? "Earth" : data.ParentBodyId;
            Astronomical? parent = Universe.CurrentSystem.Get(parentId);
            if (parent == null)
                parent = Universe.CurrentSystem.Get("Earth");
            if (parent == null || parent is not Celestial parentCelestial)
            {
                Log($"Skip {key}: parent '{parentId}' not found");
                return;
            }
            
            VehicleTemplate? template = null;
            try { template = ModLibrary.Get<VehicleTemplate>(data.TemplateId); }
            catch (Exception ex) { Log($"Template error: {ex.Message}"); }
            
            if (template == null)
            {
                // Locally-created designs may not exist in another player's
                // ModLibrary. Use their current craft as a visible proxy until
                // full part-tree serialization is available.
                template = Program.ControlledVehicle?.BodyTemplate as VehicleTemplate;
                if (!_warnedMissingTemplates.Contains(data.TemplateId))
                {
                    _warnedMissingTemplates.Add(data.TemplateId);
                    string alertMsg = template == null
                        ? $"{playerName} has vessel '{data.TemplateId}' you don't have"
                        : $"Using a local proxy model for {playerName}'s ship";
                    TimedAlert.Create(alertMsg, new byte4(255, 165, 0, 255), 5.0);  // Orange color
                    Log($"MISSING TEMPLATE: {alertMsg}");
                }
                if (template == null)
                    return;
            }
            
            Vehicle? remoteVehicle = null;
            try
            {
                // The current KSA factory creates normal craft and EVA kittens, builds
                // their part tree, and registers them with the system and parent.
                remoteVehicle = template.CreateInto(Universe.CurrentSystem, parentCelestial, vehicleId);
                Log($"CreateInto succeeded for {vehicleId}");

                SimTime localTime = Universe.GetElapsedSimTime();
                double3 positionCci = data.TargetPosition;
                double3 velocityCci = data.TargetVelocity;
                if (data.LastSituation >= 2 && data.TargetPositionCcf.Length() > 1)
                {
                    doubleQuat ccf2Cci = parentCelestial.GetCcf2Cci(localTime);
                    positionCci = data.TargetPositionCcf.Transform(ccf2Cci);
                    double3 omega = new double3(0, 0, parentCelestial.GetAngularVelocity());
                    velocityCci = data.TargetVelocityCcf.Transform(ccf2Cci) +
                        double3.Cross(omega, positionCci);
                }

                Orbit orbit = Orbit.CreateFromStateCci(parentCelestial, localTime,
                    positionCci, velocityCci, remoteVehicle.OrbitColor);
                remoteVehicle.Teleport(orbit, null, null);
                remoteVehicle.UpdatePerFrameData();
                
                // Register as remote vehicle (for physics exclusion)
                VehiclePatches.RegisterRemoteVehicle(remoteVehicle, data.OwnerName, key);
                
                _remoteVehicles[key] = remoteVehicle;
            }
            catch (Exception ex)
            {
                ModLogger.LogAlways(LogName,
                    $"CREATION FAILED for {vehicleId}: {ex}");
                if (ex.InnerException != null)
                {
                    Log($"Inner Exception: {ex.InnerException.Message}");
                    if (ex.InnerException.InnerException != null)
                    {
                        Log($"Inner Inner: {ex.InnerException.InnerException.Message}");
                    }
                }
                Log($"Stack: {ex.StackTrace}");
                
                // Clean up partial creation
                if (remoteVehicle != null)
                {
                    try
                    {
                        Universe.CurrentSystem?.Deregister(remoteVehicle);
                        // Don't call Dispose() - it might crash
                    }
                    catch { }
                }
                return;
            }
            
            AttachInterpolationState(key, data, remoteVehicle);

            ModLogger.LogAlways(LogName,
                $"CREATED {vehicleId} for {data.OwnerName} with shared-world interpolation");
        }

        private void AttachInterpolationState(
            string key, EventSyncManager.RemoteVehicleData data, Vehicle remoteVehicle)
        {
            if (!_currentUpdates.ContainsKey(key))
            {
                var update = new VesselPositionUpdate
                {
                    VehicleKey = key,
                    ParentBodyId = data.ParentBodyId ?? "Earth",
                    PositionCci = data.TargetPosition,
                    VelocityCci = data.TargetVelocity,
                    PositionCcf = data.TargetPositionCcf,
                    VelocityCcf = data.TargetVelocityCcf,
                    Orientation = data.TargetOrientation,
                    GameTimeStamp = data.SenderStateTimeSeconds,
                    ArrivalTimeSeconds = VesselPositionUpdate.GetMonotonicSeconds(),
                    Situation = data.LastSituation,
                    Vessel = remoteVehicle
                };
                _currentUpdates[key] = update;
            }
            else
            {
                _currentUpdates[key].Vessel = remoteVehicle;
            }
        }
        
        private void DestroyRemoteVehicle(string key)
        {
            if (!_remoteVehicles.TryGetValue(key, out Vehicle? vehicle))
                return;
            
            VehiclePatches.UnregisterRemoteVehicle(vehicle);
            Universe.CurrentSystem?.Deregister(vehicle);
            vehicle.Dispose();
            
            _remoteVehicles.Remove(key);
            _currentUpdates.TryRemove(key, out _);
            PositionUpdateQueue.RemoveQueue(key);
            
            Log($"Destroyed {key}");
        }
        
        public void Dispose()
        {
            foreach (var key in new List<string>(_remoteVehicles.Keys))
                DestroyRemoteVehicle(key);
            
            _remoteVehicles.Clear();
            _currentUpdates.Clear();
            _warnedMissingTemplates.Clear();
            PositionUpdateQueue.ClearAllQueues();
        }
        
        public void RemovePlayerVehicles(string playerName)
        {
            var keysToRemove = new List<string>();
            foreach (var key in _remoteVehicles.Keys)
            {
                if (key.StartsWith(playerName + "_"))
                    keysToRemove.Add(key);
            }
            foreach (var key in keysToRemove)
            {
                DestroyRemoteVehicle(key);
                Log($"Removed vehicle for disconnected player: {key}");
            }
        }
    }
}
