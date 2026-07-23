using System;
using System.Collections.Generic;
using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Extensions;
using Brutal.Numerics;
using KSA;

namespace KSA.Mods.Multiplayer
{
    public class MultiplayerWindow : ImGuiWindow, IStaticWindow
    {
        private readonly MultiplayerManager _multiplayerManager;
        private ImInputString _serverIpInput = new ImInputString(256, "localhost");
        private ImInputString _portInput = new ImInputString(10, "7777");
        private ImInputString _playerNameInput = new ImInputString(64, "Player");
        private ImInputString _passwordInput = new ImInputString(64, "");
        private ImInputString _chatInput = new ImInputString(256, "");
        private ImInputString _teleportDistanceInput = new ImInputString(32, "100");
        private ImInputString _companyNameInput = new ImInputString(64, "");
        private readonly BrowserAuthManager _browserAuth = new BrowserAuthManager();
        private bool _connectAfterAuthentication;
        
        // UI State
        private int _selectedTeleportPlayer = 0;
        private int _selectedSyncPlayer = 0;
        private int _selectedCompany = 0;
        private List<string> _chatMessages = new List<string>();
        private const int MAX_CHAT_MESSAGES = 50;
        
        public MultiplayerWindow(MultiplayerManager manager, float2 initialSize) 
            : base(initialSize, lockAspectRatio: false)
        {
            _multiplayerManager = manager;
            SetWindowTitle(ModInfo.WindowTitle);
            
            // Load defaults from settings
            _playerNameInput = new ImInputString(64, MultiplayerSettings.Current.DefaultPlayerName);
            _serverIpInput = new ImInputString(256, MultiplayerSettings.Current.LastServerAddress);
            _portInput = new ImInputString(10, MultiplayerSettings.Current.DefaultServerPort.ToString());
            _passwordInput = new ImInputString(64, MultiplayerSettings.Current.ServerPassword);
            
            // Subscribe to chat messages
            if (_multiplayerManager.ChatManager != null)
            {
                _multiplayerManager.ChatManager.OnMessageReceived += OnChatMessageReceived;
            }
            NetworkPatches.OnAuthConfigReceived += OnAuthConfigReceived;
        }

        private void OnAuthConfigReceived(Messages.AuthConfigMessage config)
        {
            if (!config.Required)
                return;

            _connectAfterAuthentication = true;
            _ = _browserAuth.SignInAsync(config.Issuer, config.ClientId, config.DisplayName);
        }
        
        private void OnChatMessageReceived(string sender, string message)
        {
            _chatMessages.Add($"[{sender}]: {message}");
            if (_chatMessages.Count > MAX_CHAT_MESSAGES)
                _chatMessages.RemoveAt(0);
        }
        
        public override void DrawContent(Viewport viewport)
        {
            if (_connectAfterAuthentication && !_browserAuth.IsBusy)
            {
                _connectAfterAuthentication = false;
                if (_browserAuth.IsAuthenticated && _browserAuth.Username != null &&
                    _browserAuth.AccessToken != null)
                {
                    _playerNameInput = new ImInputString(64, _browserAuth.Username);
                    MultiplayerSettings.Current.DefaultPlayerName = _browserAuth.Username;
                    MultiplayerSettings.Save();
                    _multiplayerManager.CompleteBrowserAuthentication(
                        _browserAuth.Username, _browserAuth.AccessToken);
                }
            }
            
            // Draw nametags above vehicles
            _multiplayerManager.NameTagRenderer?.DrawNameTags();
            
            // Check for system mismatch error
            if (!string.IsNullOrEmpty(_multiplayerManager.SystemMismatchError))
            {
                DrawSystemMismatchError();
                return; // Don't draw the rest of the UI
            }
            
            // Check for connection error (e.g., wrong password)
            if (!string.IsNullOrEmpty(_multiplayerManager.ConnectionError))
            {
                DrawConnectionError();
            }
            
            DrawConnectionSection();
            
            if (_multiplayerManager.IsConnected)
            {
                ImGui.Separator();
                DrawPlayerList();
                ImGui.Separator();
                DrawCompanySection();
                ImGui.Separator();
                DrawChatSection();
                ImGui.Separator();
                DrawSyncSection();
            }
            
            ImGui.Separator();
            DrawSettingsSection();
            ImGui.Separator();
            DrawCheatsSection();
            ImGui.Separator();
            DrawDebugSection();
            ImGui.Separator();
            DrawAboutSection();
        }
        
        private void DrawSystemMismatchError()
        {
            ImGui.TextColored(new float4(1, 0.3f, 0.3f, 1), "⚠ CONNECTION FAILED");
            ImGui.Separator();
            ImGui.Spacing();
            
            ImGui.TextColored(new float4(1, 0.8f, 0, 1), "System Mismatch!");
            ImGui.Spacing();
            
            ImGui.TextWrapped(_multiplayerManager.SystemMismatchError ?? "Unknown error");
            
            ImGui.Spacing();
            ImGui.Spacing();
            
            if (ImGui.Button("OK"))
            {
                _multiplayerManager.ClearSystemMismatchError();
            }
        }
        
        private void DrawConnectionError()
        {
            ImGui.PushStyleColor(ImGuiCol.ChildBg, new float4(0.3f, 0.1f, 0.1f, 0.8f));
            ImGui.BeginChild("ConnectionError", new float2(0, 60), ImGuiChildFlags.Borders);
            
            ImGui.TextColored(new float4(1, 0.4f, 0.4f, 1), "⚠ Connection Failed");
            ImGui.TextColored(new float4(1, 0.8f, 0.8f, 1), _multiplayerManager.ConnectionError ?? "Unknown error");
            
            ImGui.SameLine();
            ImGui.SetCursorPosX(ImGui.GetContentRegionAvail().X - 30);
            if (ImGui.SmallButton("X"))
            {
                _multiplayerManager.ClearConnectionError();
            }
            
            ImGui.EndChild();
            ImGui.PopStyleColor();
            ImGui.Spacing();
        }

        private void DrawConnectionSection()
        {
            if (!_multiplayerManager.IsConnected)
            {
                ImGui.TextColored(
                    new float4(0.4f, 0.85f, 1f, 1f),
                    "Join a multiplayer server");
                ImGui.TextWrapped(
                    "Enter the server address and click Connect. " +
                    "If required, login opens in your browser.");
                ImGui.Spacing();
            }

            // Connection Status Indicator
            if (_multiplayerManager.IsConnected)
            {
                if (_multiplayerManager.IsWorldReady)
                    ImGui.TextColored(new float4(0, 1, 0, 1), "● CONNECTED");
                else
                    ImGui.TextColored(new float4(1, 0.8f, 0, 1), "● AUTHENTICATING");
                ImGui.SameLine();
                if (_multiplayerManager.IsHost)
                    ImGui.TextColored(new float4(1, 0.8f, 0, 1), "(HOST)");
                else
                    ImGui.Text("(Client)");
            }
            else
            {
                ImGui.TextColored(new float4(1, 0, 0, 1), "● DISCONNECTED");
            }
            
            ImGui.Spacing();
            
            // Connection inputs
            ImGui.Text("Server address:"); ImGui.SameLine();
            ImGui.SetNextItemWidth(150);
            if (ImGui.InputText("##serverip", _serverIpInput))
            {
                MultiplayerSettings.Current.LastServerAddress = _serverIpInput.ToString();
                MultiplayerSettings.Save();
            }
            
            ImGui.Text("Port:"); ImGui.SameLine();
            ImGui.SetNextItemWidth(60);
            if (ImGui.InputText("##port", _portInput))
            {
                if (ushort.TryParse(_portInput.ToString(), out ushort portNum))
                {
                    MultiplayerSettings.Current.DefaultServerPort = portNum;
                    MultiplayerSettings.Save();
                }
            }
            
            ImGui.Text(_browserAuth.Status);
            if (!string.IsNullOrEmpty(_browserAuth.Error))
                ImGui.TextColored(new float4(1, 0.4f, 0.4f, 1), _browserAuth.Error);
            
            ImGui.Spacing();
            
            // Connection buttons
            if (!_multiplayerManager.IsConnected)
            {
                if (_browserAuth.IsBusy)
                {
                    ImGui.Text("Waiting for browser authentication…");
                }
                else if (ImGui.Button("Connect"))
                {
                    if (ushort.TryParse(_portInput.ToString(), out ushort port))
                    {
                        string provisionalName =
                            "Authenticating-" + Environment.ProcessId.ToString();
                        _ = _multiplayerManager.JoinSession(
                            provisionalName, _serverIpInput.ToString(), port);
                    }
                }

                if (_browserAuth.HasSavedLogin)
                {
                    ImGui.SameLine();
                    if (ImGui.Button("Forget saved login"))
                        _browserAuth.ForgetSavedLogin();
                }
            }
            else
            {
                if (ImGui.Button("Disconnect"))
                    _multiplayerManager.Disconnect();
            }
        }
        
        private void DrawPlayerList()
        {
            ImGui.Text("Players:");
            
            var players = _multiplayerManager.ConnectedPlayers;
            var subspaceManager = _multiplayerManager.SubspaceManager;
            bool isHost = _multiplayerManager.IsHost;
            string localPlayer = _multiplayerManager.LocalPlayerName ?? "";
            
            foreach (var player in players)
            {
                // Host indicator
                bool isPlayerHost = (player == "Player"); // TODO: Track actual host name
                
                // Player name with indicators
                string displayName = player;
                string? companyName = _multiplayerManager.CompanyManager?.GetCompanyName(player);
                if (player == localPlayer)
                    displayName += " (You)";
                if (!string.IsNullOrEmpty(companyName))
                    displayName += $" [{companyName}]";
                if (isPlayerHost)
                    displayName = "★ " + displayName;
                
                if (player == localPlayer)
                    ImGui.TextColored(new float4(0.5f, 1, 0.5f, 1), $"  {displayName}");
                else
                    ImGui.Text($"  {displayName}");
                
                // Time sync status indicator
                if (subspaceManager != null && player != localPlayer)
                {
                    bool sameSubspace = subspaceManager.IsInSameSubspace(player);
                    ImGui.SameLine();
                    if (sameSubspace)
                        ImGui.TextColored(new float4(0, 1, 0, 1), "[SYNC]");
                    else
                    {
                        double diff = subspaceManager.GetTimeDifference(player);
                        ImGui.TextColored(new float4(1, 0.5f, 0, 1), $"[{diff:+0.0;-0.0}s]");
                    }
                }
                
                // Kick button (host only, not for self)
                if (isHost && player != localPlayer)
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Kick##{player}"))
                    {
                        KickPlayer(player);
                    }
                }
            }
        }

        private void DrawCompanySection()
        {
            CompanyManager? companies = _multiplayerManager.CompanyManager;
            if (companies == null || !_multiplayerManager.IsWorldReady)
                return;

            ImGui.Text("Company:");
            string current = companies.IsSolo
                ? $"{companies.CurrentCompanyName} (Solo)"
                : companies.CurrentCompanyName;
            ImGui.Text($"  Current: {current}");
            if (companies.IsOwner && !companies.IsSolo)
            {
                ImGui.SameLine();
                ImGui.TextColored(new float4(0.4f, 0.85f, 1f, 1f), "(Owner)");
            }

            if (!string.IsNullOrWhiteSpace(companies.StatusMessage))
                ImGui.TextWrapped(companies.StatusMessage);

            ImGui.SetNextItemWidth(180);
            ImGui.InputText("##companyname", _companyNameInput);
            ImGui.SameLine();
            if (ImGui.Button("Create company") &&
                !string.IsNullOrWhiteSpace(_companyNameInput.ToString()))
            {
                companies.Create(_companyNameInput.ToString());
                _companyNameInput.Clear();
            }

            if (companies.Companies.Count > 0)
            {
                if (_selectedCompany >= companies.Companies.Count)
                    _selectedCompany = 0;
                CompanyManager.CompanyInfo selected = companies.Companies[_selectedCompany];
                string preview = $"{selected.Name} ({selected.MemberCount})";
                ImGui.SetNextItemWidth(180);
                if (ImGui.BeginCombo("##companypicker", preview))
                {
                    for (int i = 0; i < companies.Companies.Count; i++)
                    {
                        CompanyManager.CompanyInfo company = companies.Companies[i];
                        bool isSelected = i == _selectedCompany;
                        if (ImGui.Selectable(
                            $"{company.Name} ({company.MemberCount})", isSelected))
                            _selectedCompany = i;
                        if (isSelected)
                            ImGui.SetItemDefaultFocus();
                    }
                    ImGui.EndCombo();
                }
                ImGui.SameLine();
                if (ImGui.Button("Join company"))
                    companies.Join(companies.Companies[_selectedCompany].Id);
            }

            if (!companies.IsSolo)
            {
                if (ImGui.Button("Leave and go solo"))
                    companies.GoSolo();
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Refresh companies"))
                companies.Refresh();
        }

        private void DrawChatSection()
        {
            ImGui.Text("Chat:");
            
            // Chat history (scrollable)
            float chatHeight = 80;
            ImGui.BeginChild("ChatHistory", new float2(0, chatHeight), ImGuiChildFlags.Borders);
            foreach (var msg in _chatMessages)
            {
                ImGui.TextWrapped(msg);
            }
            // Auto-scroll to bottom
            if (ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 10)
                ImGui.SetScrollHereY(1.0f);
            ImGui.EndChild();
            
            // Chat input
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 60);
            bool enterPressed = ImGui.InputText("##chatinput", _chatInput, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            if ((ImGui.Button("Send") || enterPressed) && _chatInput.Length > 0)
            {
                string message = _chatInput.ToString();
                _multiplayerManager.ChatManager?.SendMessage(message);
                _chatInput.Clear();
            }
        }
        
        private void DrawSyncSection()
        {
            var subspaceManager = _multiplayerManager.SubspaceManager;
            if (subspaceManager == null) return;
            
            double localTime = subspaceManager.GetLocalTime();
            
            ImGui.Text("Time Sync:");
            ImGui.Text($"  Your Time: {FormatTime(localTime)}");
            
            // Show other players and their time differences
            var timeDiffs = subspaceManager.GetAllTimeDifferences();
            if (timeDiffs.Count > 0)
            {
                ImGui.Spacing();
                ImGui.Text("Other Players:");
                
                foreach (var kvp in timeDiffs)
                {
                    string playerName = kvp.Key;
                    double diff = kvp.Value;
                    bool sameSubspace = Math.Abs(diff) <= SubspaceManager.SYNC_THRESHOLD_SECONDS;
                    
                    // Color: green = same subspace, yellow = behind us, red = ahead of us
                    float4 color;
                    string status;
                    if (sameSubspace)
                    {
                        color = new float4(0, 1, 0, 1); // green
                        status = "IN SYNC";
                    }
                    else if (diff > 0)
                    {
                        color = new float4(1, 0.5f, 0, 1); // orange - they're ahead
                        status = $"+{diff:F1}s (GHOST)";
                    }
                    else
                    {
                        color = new float4(0.7f, 0.7f, 0.7f, 1); // gray - they're behind
                        status = $"{diff:F1}s (behind)";
                    }
                    
                    ImGui.TextColored(color, $"  {playerName}: {status}");
                }
                
                // Build list of players we can sync to (those ahead of us)
                var syncablePlayers = new List<string>();
                var syncableTimeDiffs = new List<double>();
                
                foreach (var kvp in timeDiffs)
                {
                    if (kvp.Value > SubspaceManager.SYNC_THRESHOLD_SECONDS)
                    {
                        syncablePlayers.Add(kvp.Key);
                        syncableTimeDiffs.Add(kvp.Value);
                    }
                }
                
                // Sync dropdown and button
                if (syncablePlayers.Count > 0)
                {
                    ImGui.Spacing();
                    
                    // Validate selection index
                    if (_selectedSyncPlayer >= syncablePlayers.Count)
                        _selectedSyncPlayer = 0;
                    
                    // Player dropdown
                    ImGui.Text("Sync to:");
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(120);
                    
                    if (ImGui.BeginCombo("##syncplayer", syncablePlayers[_selectedSyncPlayer]))
                    {
                        for (int i = 0; i < syncablePlayers.Count; i++)
                        {
                            bool isSelected = (_selectedSyncPlayer == i);
                            string label = $"{syncablePlayers[i]} (+{syncableTimeDiffs[i]:F1}s)";
                            if (ImGui.Selectable(label, isSelected))
                                _selectedSyncPlayer = i;
                            if (isSelected)
                                ImGui.SetItemDefaultFocus();
                        }
                        ImGui.EndCombo();
                    }
                    
                    // Sync button
                    ImGui.SameLine();
                    ImGui.PushStyleColor(ImGuiCol.Button, new float4(0, 0.6f, 0, 1));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new float4(0, 0.8f, 0, 1));
                    
                    string targetPlayer = syncablePlayers[_selectedSyncPlayer];
                    double targetDiff = syncableTimeDiffs[_selectedSyncPlayer];
                    
                    if (ImGui.Button("Sync"))
                    {
                        if (subspaceManager.SyncToPlayer(targetPlayer))
                        {
                            ModLogger.Log("Sync", $"Synced to {targetPlayer}");
                        }
                    }
                    
                    ImGui.PopStyleColor(2);
                    ImGui.SameLine();
                    ImGui.TextColored(new float4(0, 1, 0, 1), $"← Jump {targetDiff:F1}s forward");
                }
            }
        }
        
        private string FormatTime(double seconds)
        {
            int hours = (int)(seconds / 3600);
            int mins = (int)((seconds % 3600) / 60);
            int secs = (int)(seconds % 60);
            return $"{hours:D2}:{mins:D2}:{secs:D2}";
        }
        
        private void DrawSettingsSection()
        {
            ImGui.Text("Settings:");
            
            bool showNameTags = MultiplayerSettings.Current.ShowNameTags;
            if (ImGui.Checkbox("Show Ship Nametags", ref showNameTags))
            {
                MultiplayerSettings.Current.ShowNameTags = showNameTags;
                MultiplayerSettings.Save();
            }
            
            bool enableLogging = MultiplayerSettings.Current.EnableDebugLogging;
            if (ImGui.Checkbox("Enable Debug Logging", ref enableLogging))
            {
                MultiplayerSettings.Current.EnableDebugLogging = enableLogging;
                MultiplayerSettings.Save();
            }
        }

        private void DrawDebugSection()
        {
            // Collapsible debug section
            if (ImGui.CollapsingHeader("Debug", ImGuiTreeNodeFlags.None))
            {
                // Make section resizable via child window
                ImGui.BeginChild("DebugContent", new float2(0, 200), ImGuiChildFlags.Borders | ImGuiChildFlags.ResizeY);
                
                var subspaceManager = _multiplayerManager.SubspaceManager;
                var syncManager = _multiplayerManager.SyncManager;
                var vehicleRenderer = _multiplayerManager.VehicleRenderer;
                
                // Subspace Info
                ImGui.Text("=== Subspace (Time-Based) ===");
                if (subspaceManager != null)
                {
                    ImGui.Text($"Status: {subspaceManager.GetStatusString()}");
                    ImGui.Text($"Sync Threshold: {SubspaceManager.SYNC_THRESHOLD_SECONDS:F1}s");
                    ImGui.Text($"Sync Available: {subspaceManager.IsSyncAvailable()}");
                }
                
                ImGui.Spacing();
                
                // Time Info
                ImGui.Text("=== Time ===");
                ImGui.Text($"Local SimTime: {Universe.GetElapsedSimTime().Seconds():F3}s");
                ImGui.Text($"Simulation Speed: {Universe.SimulationSpeed}x");
                
                ImGui.Spacing();
                
                // Network Info
                ImGui.Text("=== Network ===");
                ImGui.Text($"Connected: {_multiplayerManager.IsConnected}");
                ImGui.Text($"Is Host: {_multiplayerManager.IsHost}");
                ImGui.Text($"Player Count: {_multiplayerManager.ConnectedPlayers.Count}");
                // TODO: Add latency per player when implemented
                
                ImGui.Spacing();
                
                // Vehicle Info
                ImGui.Text("=== Vehicles ===");
                if (vehicleRenderer != null)
                {
                    ImGui.Text($"Remote Vehicles: {vehicleRenderer.RemoteVehicleCount}");
                }
                if (syncManager != null)
                {
                    ImGui.Text($"Events Detected: {syncManager.EventCount}");
                }
                
                ImGui.Spacing();
                
                // Players & Time Sync
                ImGui.Text("=== Players & Time ===");
                if (subspaceManager != null)
                {
                    string localPlayer = _multiplayerManager.LocalPlayerName ?? "";
                    double localTime = subspaceManager.GetLocalTime();
                    
                    foreach (var player in _multiplayerManager.ConnectedPlayers)
                    {
                        double theirTime = subspaceManager.GetPlayerTime(player);
                        double diff = theirTime - localTime;
                        bool sameSubspace = subspaceManager.IsInSameSubspace(player);
                        
                        string status = player == localPlayer ? "(You)" : 
                            (sameSubspace ? "[SYNC]" : $"[{diff:+0.0;-0.0}s]");
                        ImGui.Text($"  {player}: T={theirTime:F1}s {status}");
                    }
                }
                
                ImGui.EndChild();
            }
        }
        
        private void DrawCheatsSection()
        {
            if (!_multiplayerManager.IsConnected)
                return;
            
            if (ImGui.CollapsingHeader("Cheats"))
            {
                DrawTeleportSection();
            }
        }
        
        private void DrawTeleportSection()
        {
            var players = _multiplayerManager.ConnectedPlayers;
            string localPlayer = _multiplayerManager.LocalPlayerName ?? "";
            var subspaceManager = _multiplayerManager.SubspaceManager;
            
            // Build list of other players that are in sync
            var syncedPlayers = new List<string>();
            foreach (var p in players)
            {
                if (p != localPlayer)
                {
                    bool inSync = subspaceManager?.IsInSameSubspace(p) ?? false;
                    if (inSync)
                        syncedPlayers.Add(p);
                }
            }
            
            if (syncedPlayers.Count == 0)
            {
                ImGui.TextColored(new float4(0.7f, 0.7f, 0.7f, 1), "No synced players to teleport to");
                ImGui.TextColored(new float4(1, 0.5f, 0, 1), "(Players must be in sync first)");
                return;
            }
            
            // Player dropdown
            ImGui.Text("Target Player:");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(120);
            
            string[] playerArray = syncedPlayers.ToArray();
            if (_selectedTeleportPlayer >= playerArray.Length)
                _selectedTeleportPlayer = 0;
            
            if (ImGui.BeginCombo("##teleportplayer", playerArray[_selectedTeleportPlayer]))
            {
                for (int i = 0; i < playerArray.Length; i++)
                {
                    bool isSelected = (_selectedTeleportPlayer == i);
                    if (ImGui.Selectable(playerArray[i], isSelected))
                        _selectedTeleportPlayer = i;
                    if (isSelected)
                        ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
            
            // Distance input
            ImGui.Text("Distance (m):");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(80);
            ImGui.InputText("##teleportdist", _teleportDistanceInput);
            
            // Teleport button
            ImGui.SameLine();
            if (ImGui.Button("Teleport"))
            {
                string targetPlayer = playerArray[_selectedTeleportPlayer];
                if (float.TryParse(_teleportDistanceInput.ToString(), out float distance))
                {
                    TeleportToPlayer(targetPlayer, distance);
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Clone ship"))
            {
                string targetPlayer = playerArray[_selectedTeleportPlayer];
                CloneAndControlPlayerShip(targetPlayer);
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Create a controllable local copy of this player's synced ship");
        }

        private void KickPlayer(string playerName)
        {
            ModLogger.Log("Players", $"Kicking player: {playerName}");
            
            // Send kick message to player first
            _multiplayerManager.ChatManager?.SendSystemMessage($"{playerName} was kicked from the server.");
            
            // TODO: Send actual kick message via network, then disconnect them
            // For now just log it
            ModLogger.Log("Players", $"TODO: Implement actual kick for {playerName}");
        }
        
        private void TeleportToPlayer(string targetPlayer, float distance)
        {
            ModLogger.Log("GOTO", $"Teleport requested to {targetPlayer} at {distance}m distance");

            try
            {
            var syncManager = _multiplayerManager.SyncManager;
            var vehicleRenderer = _multiplayerManager.VehicleRenderer;
            
            if (syncManager == null || vehicleRenderer == null)
            {
                ModLogger.Log("GOTO", "ERROR: SyncManager or VehicleRenderer is null");
                return;
            }
            
            // Find the target player's remote vehicle data
            var remoteVehicles = syncManager.GetRemoteVehicles();
            EventSyncManager.RemoteVehicleData? targetData = null;
            
            foreach (var kvp in remoteVehicles)
            {
                if (kvp.Value.OwnerName == targetPlayer &&
                    (targetData == null || kvp.Value.LastUpdate > targetData.LastUpdate))
                {
                    targetData = kvp.Value;
                }
            }
            
            if (targetData == null)
            {
                ModLogger.Log("GOTO", $"ERROR: Could not find vehicle data for {targetPlayer}");
                return;
            }
            
            // Get local vehicle
            Vehicle? localVehicle = Program.ControlledVehicle;
            if (localVehicle == null)
            {
                ModLogger.Log("GOTO", "ERROR: No local controlled vehicle");
                return;
            }
            
            // Get parent celestial
            string parentId = string.IsNullOrEmpty(targetData.ParentBodyId) ? "Earth" : targetData.ParentBodyId;
            Celestial? parent = Universe.CurrentSystem?.Get(parentId) as Celestial;
            if (parent == null)
            {
                ModLogger.Log("GOTO", $"ERROR: Parent body {parentId} not found");
                TimedAlert.Create($"Cannot teleport: {parentId} was not found", Color.Red, 4.0);
                return;
            }

            if (localVehicle.Parent?.Id != parent.Id)
            {
                ModLogger.Log("GOTO", $"ERROR: Target orbits {parent.Id}, local vehicle orbits {localVehicle.Parent?.Id}");
                TimedAlert.Create("Teleport requires both ships to orbit the same body", Color.Red, 5.0);
                return;
            }

            SimTime localTime = Universe.GetElapsedSimTime();
            double3 targetPos;
            double3 targetVel;
            double3 offsetDirection;

            if (targetData.LastSituation >= 2)
            {
                // Surface states stay fixed to the rotating body and cannot be
                // propagated as Kepler orbits.
                doubleQuat ccf2Cci = parent.GetCcf2Cci(localTime);
                targetPos = targetData.TargetPositionCcf.Transform(ccf2Cci);
                double3 omega = new double3(0, 0, parent.GetAngularVelocity());
                targetVel = targetData.TargetVelocityCcf.Transform(ccf2Cci) +
                    double3.Cross(omega, targetPos);

                double3 horizontalDirection = targetData.TargetVelocityCcf;
                if (horizontalDirection.Length() < 0.1)
                {
                    double3 up = targetData.TargetPositionCcf.Normalized();
                    double3 reference = Math.Abs(up.Z) < 0.9
                        ? new double3(0, 0, 1)
                        : new double3(0, 1, 0);
                    horizontalDirection = double3.Cross(up, reference);
                }

                offsetDirection = horizontalDirection.Normalized().Transform(ccf2Cci);
            }
            else
            {
                // Propagate orbital state from the sender epoch to our current time.
                SimTime senderTime = new SimTime(targetData.SenderStateTimeSeconds);
                Orbit targetOrbit = Orbit.CreateFromStateCci(
                    parent, senderTime, targetData.TargetPosition,
                    targetData.TargetVelocity, localVehicle.OrbitColor);
                StateVectors targetState = targetOrbit.GetStateVectorsAt(localTime);
                targetPos = targetState.PositionCci;
                targetVel = targetState.VelocityCci;
                offsetDirection = targetVel.Normalized();
            }

            double3 offsetPos = targetPos - offsetDirection * distance;

            // KSA's native teleport updates analytic, kinematic, bubble, and
            // physics state together. SetFlightPlan alone only moved the orbit.
            Orbit orbit = Orbit.CreateFromStateCci(parent, localTime, offsetPos, targetVel, localVehicle.OrbitColor);
            localVehicle.Teleport(orbit, null, null);
            UpdateVehicleKinematicStates(localVehicle, orbit.StateVectors);
            localVehicle.UpdatePerFrameData();
            Universe.CurrentSystem?.UpdatePerFrameData();

            localVehicle.GetPhysicsStatesMutable().GetStatesCci(
                out double3 actualPosition, out _, out _);
            double teleportError = (actualPosition - offsetPos).Length();
            if (teleportError > Math.Max(25.0, distance * 2.0))
            {
                ModLogger.Log("GOTO",
                    $"Native teleport verification failed by {teleportError:F1}m; applying analytic fallback");
                localVehicle.SetFlightPlan(
                    new FlightPlan(orbit, new KeyHash((uint)localVehicle.Id.GetHashCode())));
                UpdateVehicleKinematicStates(localVehicle, orbit.StateVectors);
                localVehicle.UpdatePerFrameData();
                Universe.CurrentSystem?.UpdatePerFrameData();
                localVehicle.GetPhysicsStatesMutable().GetStatesCci(
                    out actualPosition, out _, out _);
                teleportError = (actualPosition - offsetPos).Length();
            }

            if (teleportError > Math.Max(25.0, distance * 2.0))
                throw new InvalidOperationException(
                    $"KSA kept the ship {teleportError:F0} m from the requested destination.");
            
            ModLogger.Log("GOTO", $"SUCCESS: Teleported to {targetPlayer} at {distance}m distance");
            ModLogger.Log("GOTO", $"  Target pos: ({targetPos.X:F0},{targetPos.Y:F0},{targetPos.Z:F0})");
            ModLogger.Log("GOTO", $"  New pos: ({offsetPos.X:F0},{offsetPos.Y:F0},{offsetPos.Z:F0})");
            ModLogger.Log("GOTO", $"  State time: {localTime.Seconds():F3}s");
            ModLogger.Log("GOTO", $"  Verified error: {teleportError:F2}m");
            
            // Force remote vehicle to resync visual to network position
            targetData.SituationChanged = true;
            Universe.CurrentSystem?.UpdatePerFrameData();
            TimedAlert.Create($"Teleported near {targetPlayer}", Color.Green, 4.0);
            }
            catch (Exception ex)
            {
                ModLogger.Log("GOTO", $"ERROR: Teleport failed: {ex}");
                TimedAlert.Create($"Teleport failed: {ex.Message}", Color.Red, 5.0);
            }
        }

        private void CloneAndControlPlayerShip(string targetPlayer)
        {
            var syncManager = _multiplayerManager.SyncManager;
            var vehicleRenderer = _multiplayerManager.VehicleRenderer;
            if (syncManager == null || vehicleRenderer == null)
                return;

            foreach (var pair in syncManager.GetRemoteVehicles())
            {
                if (!pair.Value.OwnerName.Equals(targetPlayer, StringComparison.OrdinalIgnoreCase))
                    continue;

                Vehicle? vehicle = vehicleRenderer.ClaimRemoteVehicleCopy(pair.Key);
                if (vehicle == null)
                    break;

                Program.GetMainCamera().SetFollow(
                    vehicle, tidalLocking: false, changeControl: true, alert: true);
                TimedAlert.Create(
                    $"Cloned {targetPlayer}'s ship. You now control the copy.",
                    Color.Green, 5.0);
                ModLogger.Log("GOTO", $"Cloned and took control of {pair.Key} as {vehicle.Id}");
                return;
            }

            TimedAlert.Create($"No synced ship found for {targetPlayer}", Color.Red, 4.0);
        }
        
        /// <summary>
        /// Update vehicle's KinematicStates to match a new orbit.
        /// Uses reflection to access private _lastKinematicStates field.
        /// </summary>
        private void UpdateVehicleKinematicStates(Vehicle vehicle, StateVectors stateVectors)
        {
            try
            {
                vehicle.GetPhysicsStatesMutable().UpdateFromAnalytic(
                    vehicle.Orbit, in stateVectors, vehicle.Body2Cce, vehicle.BodyRates, vehicle.Situation);
                ModLogger.Log("GOTO", $"Updated physics states to {stateVectors.StateTime.Seconds():F3}s");
            }
            catch (Exception ex)
            {
                ModLogger.Log("GOTO", $"ERROR updating KinematicStates: {ex.Message}");
            }
        }
        
        private void DrawAboutSection()
        {
            if (ImGui.CollapsingHeader("About", ImGuiTreeNodeFlags.None))
            {
                ImGui.Spacing();
                ImGui.Text(ModInfo.FullName);
                ImGui.Text($"Current maintainer: {ModInfo.Author}");
                ImGui.Text($"Originally created by: {ModInfo.OriginalAuthor}");
                ImGui.Spacing();
                
                ImGui.Text("GitHub:");
                ImGui.SameLine();
                ImGui.TextColored(new float4(0.4f, 0.7f, 1.0f, 1.0f), ModInfo.GitHubUrl);
                
                if (ImGui.Button("Copy GitHub URL"))
                {
                    ImGui.SetClipboardText(ModInfo.GitHubUrl);
                }
                
                ImGui.Spacing();
            }
        }
    }
}
