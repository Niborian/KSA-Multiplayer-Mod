using System;
using System.Collections.Generic;
using System.Linq;
using Brutal;
using Brutal.RakNetApi;
using KSA.Networking;
using KSA.Networking.Messages;
using System.Reflection;

namespace KSA.Multiplayer.DedicatedServer
{
    public class DedicatedServer : IDisposable
    {
        private RakPeerInstance _instance;
        private bool _instanceCreated;
        private readonly List<ConnectedPeer> _connections = new();
        private readonly Dictionary<ClientId, PlayerInfo> _players = new();
        private readonly Dictionary<ClientId, string> _playerIPs = new();
        private bool _running;
        private readonly ServerConfig _config;
        private ClientId _serverClientId;
        
        // Custom message IDs (must match client)
        private const byte MSG_ID_KSA_CHAT_REQUEST = 136;
        private const byte MSG_ID_KSA_CHAT_DISPLAY = 137;
        private const byte MSG_ID_MULTIPLAYER_CHAT = 140;
        private const byte MSG_ID_VEHICLE_STATE = 200;
        private const byte MSG_ID_TIME_SYNC = 201;
        private const byte MSG_ID_VEHICLE_DESIGN = 202;
        private const byte MSG_ID_ORBIT_SYNC = 203;
        private const byte MSG_ID_SYSTEM_CHECK = 204;
        private const byte MSG_ID_SERVER_HEARTBEAT = 205;
        private const byte MSG_ID_PASSWORD_AUTH = 206;
        private const byte MSG_ID_AUTH_STATUS = 208;
        private const byte MSG_ID_COMPANY_COMMAND = 209;
        private const byte MSG_ID_VEHICLE_REMOVE = 211;
        
        private const int HEARTBEAT_INTERVAL_MS = 3000;
        private DateTime _lastHeartbeatTime = DateTime.MinValue;
        
        // Authoritative server time tracking
        private double _serverTimeSeconds = 0;
        private DateTime _serverTimeStarted = DateTime.MinValue;
        private bool _serverTimeInitialized = false;
        
        // Password authentication tracking
        private readonly Dictionary<ClientId, DateTime> _pendingAuth = new();
        private readonly HashSet<ClientId> _authenticatedClients = new();
        private readonly WorldStateStore _worldState = new();
        private readonly CompanyRegistry _companies = new();
        private const double AUTH_TIMEOUT_SECONDS = 660.0;

        // Console input handling
        private Thread? _consoleThread;

        public DedicatedServer(ServerConfig config)
        {
            _config = config;
        }

        public bool Start()
        {
            ServerConsole.Info($"Server: {_config.ServerName}");
            ServerConsole.Info($"Port: {_config.Port}, Max Players: {_config.MaxPlayers}");
            ServerConsole.Info($"System: {_config.SystemId} ({_config.SystemDisplayName})");
            if (!string.IsNullOrEmpty(_config.Password))
                ServerConsole.Warning("Password protection: ENABLED");
            
            ServerLogger.Log($"Server: {_config.ServerName}");
            ServerLogger.Log($"Starting on port {_config.Port}, max players: {_config.MaxPlayers}");
            
            _instance = RakNetLibrary.CreateInstance();
            _instanceCreated = true;
            
            var socketDescriptor = new SocketDescriptor(null!, (ushort)_config.Port);
            var result = _instance.Startup((ushort)_config.MaxPlayers, 
                new Span<SocketDescriptor>(ref socketDescriptor), -99999);
            
            if (result != StartupResult.RaknetStarted)
            {
                ServerConsole.Error($"Failed to start RakNet: {result}");
                return false;
            }
            
            _instance.SetMaximumIncomingConnections((ushort)_config.MaxPlayers);
            _serverClientId = ClientId.FromGuid(_instance.GetMyGUID());
            _running = true;
            
            ServerConsole.Success("Server started successfully!");
            ServerConsole.Info("Type 'help' for available commands.");
            Console.WriteLine();
            
            return true;
        }

        public unsafe void Run()
        {
            Console.CancelKeyPress += OnCancelKeyPress;
            _lastHeartbeatTime = DateTime.UtcNow;
            
            // Start console input thread
            _consoleThread = new Thread(ConsoleInputLoop) { IsBackground = true };
            _consoleThread.Start();
            
            while (_running)
            {
                Packet* packet = _instance.Receive();
                
                while (packet != null)
                {
                    ProcessPacket(packet);
                    _instance.DeallocatePacket(packet);
                    packet = _instance.Receive();
                }
                
                if ((DateTime.UtcNow - _lastHeartbeatTime).TotalMilliseconds >= HEARTBEAT_INTERVAL_MS)
                {
                    SendHeartbeat();
                    _lastHeartbeatTime = DateTime.UtcNow;
                }
                
                // Check for auth timeouts
                CheckAuthTimeouts();
                
                Thread.Sleep(10);
            }
            
            Console.CancelKeyPress -= OnCancelKeyPress;
        }
        
        private void ConsoleInputLoop()
        {
            while (_running)
            {
                try
                {
                    var input = Console.ReadLine();
                    if (string.IsNullOrWhiteSpace(input)) continue;
                    ProcessCommand(input.Trim());
                }
                catch { }
            }
        }
        
        private void ProcessCommand(string input)
        {
            var parts = input.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return;
            
            var cmd = parts[0].ToLower();
            var arg = parts.Length > 1 ? parts[1] : "";
            
            switch (cmd)
            {
                case "help":
                    ServerConsole.PrintHelp();
                    break;
                    
                case "status":
                    ServerConsole.PrintStatus(_players.Count, _config.MaxPlayers, 
                        _players.Values.Select(p => p.Name).ToList());
                    break;
                    
                case "list":
                    ListPlayers();
                    break;
                    
                case "say":
                    if (!string.IsNullOrEmpty(arg))
                        BroadcastChat($"[Server] {arg}");
                    else
                        ServerConsole.Warning("Usage: say <message>");
                    break;
                    
                case "kick":
                    if (!string.IsNullOrEmpty(arg))
                        KickPlayer(arg);
                    else
                        ServerConsole.Warning("Usage: kick <player name>");
                    break;
                    
                case "ban":
                    if (!string.IsNullOrEmpty(arg))
                        BanPlayer(arg);
                    else
                        ServerConsole.Warning("Usage: ban <player name>");
                    break;
                    
                case "unban":
                    if (!string.IsNullOrEmpty(arg))
                    {
                        _config.UnbanIP(arg);
                        ServerConsole.Admin($"Unbanned IP: {arg}");
                    }
                    else
                        ServerConsole.Warning("Usage: unban <ip>");
                    break;
                    
                case "banlist":
                    ShowBanList();
                    break;
                    
                case "stop":
                case "quit":
                case "exit":
                    GracefulShutdown();
                    break;
                    
                default:
                    ServerConsole.Warning($"Unknown command: {cmd}. Type 'help' for commands.");
                    break;
            }
        }
        
        private void ListPlayers()
        {
            if (_players.Count == 0)
            {
                ServerConsole.Info("No players connected.");
                return;
            }
            
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.White;
            Console.WriteLine($"Connected Players ({_players.Count}/{_config.MaxPlayers}):");
            
            int i = 1;
            foreach (var kvp in _players)
            {
                var ip = _playerIPs.TryGetValue(kvp.Key, out var playerIp) ? playerIp : "unknown";
                Console.WriteLine($"  {i}. {kvp.Value.Name} ({ip})");
                i++;
            }
            Console.ResetColor();
            Console.WriteLine();
        }
        
        private void ShowBanList()
        {
            if (_config.BannedIPs.Count == 0)
            {
                ServerConsole.Info("No banned IPs.");
                return;
            }
            
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("Banned IPs:");
            foreach (var ip in _config.BannedIPs)
                Console.WriteLine($"  {ip}");
            Console.ResetColor();
            Console.WriteLine();
        }

        private void KickPlayer(string name)
        {
            var player = _players.FirstOrDefault(p => 
                p.Value.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            
            if (player.Value == null)
            {
                ServerConsole.Warning($"Player '{name}' not found.");
                return;
            }
            
            var peer = _connections.FirstOrDefault(p => p.ClientId == player.Key);
            if (peer != null)
            {
                _instance.CloseConnection(peer.Address, true);
                ServerConsole.Admin($"Kicked player: {player.Value.Name}");
            }
        }
        
        private void BanPlayer(string name)
        {
            var player = _players.FirstOrDefault(p => 
                p.Value.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            
            if (player.Value == null)
            {
                ServerConsole.Warning($"Player '{name}' not found.");
                return;
            }
            
            if (_playerIPs.TryGetValue(player.Key, out var ip))
            {
                _config.BanIP(ip);
                ServerConsole.Admin($"Banned player: {player.Value.Name} (IP: {ip})");
                
                // Also kick them
                var peer = _connections.FirstOrDefault(p => p.ClientId == player.Key);
                if (peer != null)
                    _instance.CloseConnection(peer.Address, true);
            }
            else
            {
                ServerConsole.Warning($"Could not get IP for player '{name}'.");
            }
        }
        
        private void BroadcastChat(string message)
        {
            var chatMsg = new DisplayChatMessage(message);
            BroadcastToAll(chatMsg.Serialise());
            ServerConsole.Chat("Server", message.Replace("[Server] ", ""));
        }
        
        private void SendMotd(ClientId targetId)
        {
            if (string.IsNullOrEmpty(_config.Motd)) return;
            
            var motdMsg = new DisplayChatMessage($"[Server] {_config.Motd}");
            SendTo(targetId, motdMsg.Serialise());
        }
        
        private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            GracefulShutdown();
        }
        
        public void GracefulShutdown()
        {
            if (!_running) return;
            
            ServerConsole.Warning("Shutting down server...");
            BroadcastChat("Server is shutting down!");
            
            Thread.Sleep(500);
            
            foreach (var peer in _connections.ToList())
                _instance.CloseConnection(peer.Address, true);
            
            Thread.Sleep(100);
            _running = false;
        }
        
        private void SendHeartbeat()
        {
            if (_connections.Count == 0) return;
            
            // Get current authoritative server time
            double serverTime = GetServerTime();
            
            // Serialize the heartbeat message with time
            var heartbeatMsg = new ServerHeartbeatMessage(serverTime);
            BroadcastToAll(heartbeatMsg.Serialise());
        }
        
        /// <summary>
        /// Get current authoritative server time.
        /// Time starts when first player joins and advances with wall-clock time.
        /// </summary>
        private double GetServerTime()
        {
            if (!_serverTimeInitialized)
                return 0;
            
            return _serverTimeSeconds + (DateTime.UtcNow - _serverTimeStarted).TotalSeconds;
        }
        
        /// <summary>
        /// Initialize server time from the first player's time.
        /// Called when receiving first VehicleStateMessage or TimeSyncMessage.
        /// </summary>
        private void InitializeServerTime(double clientTime)
        {
            if (_serverTimeInitialized)
                return;
            
            _serverTimeSeconds = clientTime;
            _serverTimeStarted = DateTime.UtcNow;
            _serverTimeInitialized = true;
            ServerConsole.Info($"Server time initialized to {clientTime:F1}s from first player");
            ServerLogger.Log($"Server time initialized: {clientTime:F1}s");
        }

        private unsafe void ProcessPacket(Packet* packet)
        {
            byte messageId = *packet->Data;
            
            switch ((DefaultMessageIDTypes)messageId)
            {
                case DefaultMessageIDTypes.NewIncomingConnection:
                    OnPeerConnected(packet);
                    return;
                    
                case DefaultMessageIDTypes.DisconnectionNotification:
                case DefaultMessageIDTypes.ConnectionLost:
                    OnPeerDisconnected(packet);
                    return;
            }
            
            if (messageId < 134) return;
            
            var senderId = ClientId.FromGuid(packet->Guid);
            int payloadLength = (int)packet->Length - 1;
            ReadOnlySpan<byte> payload = new ReadOnlySpan<byte>(packet->Data + 1, payloadLength);
            
            switch (messageId)
            {
                case (byte)GameMessageId.FirstGameMessageId:
                    HandleJoinRequest(senderId, payload, packet);
                    break;
                    
                case MSG_ID_PASSWORD_AUTH:
                    HandlePasswordAuth(senderId, payload);
                    break;

                case MSG_ID_COMPANY_COMMAND:
                    if (IsAuthenticated(senderId))
                        HandleCompanyCommand(senderId, payload);
                    break;

                case MSG_ID_VEHICLE_REMOVE:
                    if (IsAuthenticated(senderId))
                        HandleVehicleRemove(senderId, payload, packet->Data, (int)packet->Length);
                    break;
                    
                case MSG_ID_KSA_CHAT_REQUEST:
                case MSG_ID_KSA_CHAT_DISPLAY:
                case MSG_ID_MULTIPLAYER_CHAT:
                case MSG_ID_ORBIT_SYNC:
                case MSG_ID_TIME_SYNC:
                    if (IsAuthenticated(senderId))
                        RelayToOthers(senderId, packet->Data, (int)packet->Length);
                    break;

                case MSG_ID_VEHICLE_DESIGN:
                    if (IsAuthenticated(senderId))
                        HandleVehicleDesign(senderId, payload, packet->Data, (int)packet->Length);
                    break;
                    
                case MSG_ID_VEHICLE_STATE:
                    // Extract time from VehicleStateMessage to initialize server time
                    if (!_serverTimeInitialized)
                    {
                        try
                        {
                            var stateMsg = GameMessage.Deserialise<VehicleStateMessage>(payload);
                            if (stateMsg != null && stateMsg.StateTimeSeconds > 0)
                            {
                                InitializeServerTime(stateMsg.StateTimeSeconds);
                            }
                        }
                        catch { /* Ignore deserialization errors */ }
                    }
                    
                    if (IsAuthenticated(senderId))
                        HandleVehicleState(senderId, payload, packet->Data, (int)packet->Length);
                    break;
            }
        }

        private bool IsAuthenticated(ClientId clientId) =>
            _authenticatedClients.Contains(clientId);

        private unsafe void HandleVehicleDesign(
            ClientId senderId, ReadOnlySpan<byte> payload, byte* packetData, int packetLength)
        {
            try
            {
                var message = GameMessage.Deserialise<VehicleDesignSyncMessage>(payload);
                if (message == null || !ValidateVehicleOwner(senderId, message.OwnerPlayerName))
                    return;

                _worldState.SetDesign(
                    message.OwnerPlayerName, message.VehicleId,
                    new ReadOnlySpan<byte>(packetData, packetLength).ToArray());
                ServerLogger.Log(
                    $"World design cached: {message.OwnerPlayerName}/{message.VehicleId} template={message.TemplateId}");
                RelayToOthers(senderId, packetData, packetLength);
            }
            catch (Exception ex)
            {
                ServerLogger.Log($"Vehicle design rejected: {ex.Message}");
            }
        }

        private unsafe void HandleVehicleState(
            ClientId senderId, ReadOnlySpan<byte> payload, byte* packetData, int packetLength)
        {
            try
            {
                var message = GameMessage.Deserialise<VehicleStateMessage>(payload);
                if (message == null || !ValidateVehicleOwner(senderId, message.OwnerPlayerName))
                    return;

                _worldState.SetState(
                    message.OwnerPlayerName, message.VehicleId,
                    new ReadOnlySpan<byte>(packetData, packetLength).ToArray());
                RelayToOthers(
                    senderId, packetData, packetLength,
                    PacketReliability.UnreliableSequenced, 1);
            }
            catch (Exception ex)
            {
                ServerLogger.Log($"Vehicle state rejected: {ex.Message}");
            }
        }

        private bool ValidateVehicleOwner(ClientId senderId, string claimedOwner)
        {
            if (_players.TryGetValue(senderId, out PlayerInfo? player) &&
                player.Name.Equals(claimedOwner, StringComparison.Ordinal))
            {
                return true;
            }

            ServerLogger.Log(
                $"Rejected vehicle packet with mismatched owner '{claimedOwner}' from {senderId}");
            return false;
        }

        private unsafe void HandleVehicleRemove(
            ClientId senderId, ReadOnlySpan<byte> payload, byte* packetData, int packetLength)
        {
            var message = GameMessage.Deserialise<VehicleRemoveMessage>(payload);
            if (message == null || !ValidateVehicleOwner(senderId, message.OwnerPlayerName))
                return;

            _worldState.Remove(message.OwnerPlayerName, message.VehicleId);
            RelayToOthers(senderId, packetData, packetLength);
            ServerLogger.Log(
                $"World vehicle removed: {message.OwnerPlayerName}/{message.VehicleId}");
        }

        private void SendWorldSnapshot(ClientId targetId)
        {
            string targetName = _players.TryGetValue(targetId, out PlayerInfo? target)
                ? target.Name
                : string.Empty;
            IReadOnlyList<byte[]> packets = _worldState.GetSnapshotPackets(
                targetName, out int designs, out int states);
            foreach (byte[] packet in packets)
                SendTo(targetId, packet);

            ServerLogger.Log(
                $"World snapshot sent to {_players.GetValueOrDefault(targetId)?.Name}: " +
                $"{designs} designs, {states} states");
        }

        private unsafe void HandleJoinRequest(ClientId senderId, ReadOnlySpan<byte> payload, Packet* packet)
        {
            try
            {
                var request = GameMessage.Deserialise<JoinGameRequestMessage>(payload)
                    ?? throw new InvalidDataException("Join request was empty.");
                var playerInfo = request.PlayerInfo
                    ?? throw new InvalidDataException("Join request had no player information.");
                var playerName = playerInfo.Name;
                
                // Get player IP
                var address = packet->SystemAddress;
                string ip = address.ToString().Split(':')[0];
                
                // Check if banned
                if (_config.IsIPBanned(ip))
                {
                    ServerConsole.Warning($"Banned player tried to join: {playerName} ({ip})");
                    var response = CreateJoinResponse(
                        false, "You are banned from this server.",
                        new List<KeyValuePair<ClientId, PlayerInfo>>());
                    SendTo(senderId, response.Serialise());
                    
                    var peer = _connections.FirstOrDefault(p => p.ClientId == senderId);
                    if (peer != null)
                        _instance.CloseConnection(peer.Address, true);
                    return;
                }
                
                // Mark as pending auth if password is required
                bool passwordRequired = _config.RequireOidc || !string.IsNullOrEmpty(_config.Password);
                if (passwordRequired)
                {
                    _pendingAuth[senderId] = DateTime.UtcNow;
                    ServerConsole.Network(
                        $"Player {playerName} pending browser authentication");
                }
                
                // Add player
                // Do not retain a PlayerInfo object deserialized from another
                // process. Reconstructing it also avoids null entries when the
                // KSA player list is serialized under Wine.
                _players[senderId] = new PlayerInfo(playerName);
                _playerIPs[senderId] = ip;
                
                // Send join response
                var acceptResponse = CreateJoinResponse(
                    true, "Welcome!", CreatePlayerList());
                
                ServerConsole.Network($"Sending join response to {playerName}");
                SendTo(senderId, acceptResponse.Serialise());

                var authConfig = new AuthConfigMessage(
                    _config.RequireOidc, _config.OidcIssuer,
                    _config.OidcClientId, _config.OidcDisplayName);
                ServerConsole.Network($"Sending browser authentication config to {playerName}");
                SendTo(senderId, authConfig.Serialise());
                
                // Send system check
                var systemCheck = new SystemCheckMessage(_config.SystemId, _config.SystemDisplayName);
                SendTo(senderId, systemCheck.Serialise());
                
                // Send MOTD
                SendMotd(senderId);
                
                // Send initial time sync if server time is initialized
                if (_serverTimeInitialized)
                {
                    var initialHeartbeat = new ServerHeartbeatMessage(GetServerTime());
                    SendTo(senderId, initialHeartbeat.Serialise());
                    ServerConsole.Network($"Sent initial time sync to {playerName}: {GetServerTime():F1}s");
                }
                
                ServerLogger.Log($"Player joined: {playerName} ({ip})");
                ServerConsole.PlayerJoin(playerName);
                
                if (!passwordRequired)
                    CompleteAuthentication(senderId, playerName);
            }
            catch (Exception ex)
            {
                ServerLogger.Log($"Join request error: {ex.Message}");
            }
        }
        
        private void HandlePasswordAuth(ClientId senderId, ReadOnlySpan<byte> payload)
        {
            // If no authentication is required, ignore
            if (!_config.RequireOidc && string.IsNullOrEmpty(_config.Password))
            {
                _pendingAuth.Remove(senderId);
                return;
            }
            
            try
            {
                var authMsg = GameMessage.Deserialise<PasswordAuthMessage>(payload);
                string playerName = _players.TryGetValue(senderId, out var info) ? info.Name : "Unknown";
                
                bool authenticated;
                string authenticatedName = playerName;
                if (_config.RequireOidc)
                {
                    (authenticated, authenticatedName) = ValidateOidcToken(authMsg.Password, playerName);
                }
                else
                {
                    authenticated = authMsg.Password == _config.Password;
                }

                if (authenticated)
                {
                    if (_players.TryGetValue(senderId, out var authenticatedPlayer))
                        authenticatedPlayer.SetName(authenticatedName);

                    CompleteAuthentication(senderId, authenticatedName);
                    ServerConsole.Success(
                        $"Player {authenticatedName} authenticated successfully");
                    ServerLogger.Log($"Player authenticated: {playerName} -> {authenticatedName}");
                }
                else
                {
                    // Password wrong - kick
                    ServerConsole.Warning($"Authentication failed for {playerName} - kicking");
                    ServerLogger.Log($"Authentication failed for {playerName}");
                    
                    SendTo(senderId,
                        new AuthStatusMessage(false, playerName, "Authentication failed.").Serialise());
                    
                    var peer = _connections.FirstOrDefault(p => p.ClientId == senderId);
                    if (peer != null)
                    {
                        Thread.Sleep(100); // Give time for message to send
                        _instance.CloseConnection(peer.Address, true);
                    }
                    
                    // Clean up
                    _pendingAuth.Remove(senderId);
                    _players.Remove(senderId);
                    _playerIPs.Remove(senderId);
                }
            }
            catch (Exception ex)
            {
                ServerLogger.Log($"Password auth error: {ex.Message}");
            }
        }

        private void CompleteAuthentication(ClientId senderId, string playerName)
        {
            _pendingAuth.Remove(senderId);
            _authenticatedClients.Add(senderId);
            _companies.EnsurePlayer(playerName);
            SendTo(senderId,
                new AuthStatusMessage(true, playerName, "World ready.").Serialise());
            SendWorldSnapshot(senderId);
            BroadcastPlayersUpdate();
            BroadcastCompanyStates();
        }

        private void HandleCompanyCommand(ClientId senderId, ReadOnlySpan<byte> payload)
        {
            try
            {
                var command = GameMessage.Deserialise<CompanyCommandMessage>(payload);
                if (command == null || !_players.TryGetValue(senderId, out PlayerInfo? player))
                    return;

                (bool success, string message) result = command.Action switch
                {
                    CompanyCommandMessage.Refresh => (true, "Company list refreshed."),
                    CompanyCommandMessage.Create => _companies.Create(player.Name, command.Value),
                    CompanyCommandMessage.Join => _companies.Join(player.Name, command.Value),
                    CompanyCommandMessage.Leave => _companies.GoSolo(player.Name),
                    CompanyCommandMessage.Solo => _companies.GoSolo(player.Name),
                    _ => (false, "Unknown company action.")
                };

                ServerLogger.Log(
                    $"Company action {command.Action} by {player.Name}: " +
                    $"{result.success} {result.message}");
                if (result.success)
                    BroadcastCompanyStates(result.message);
                else
                    SendCompanyState(senderId, false, result.message);
            }
            catch (Exception ex)
            {
                ServerLogger.Log($"Company command failed: {ex.Message}");
                SendCompanyState(senderId, false, ex.Message);
            }
        }

        private void BroadcastCompanyStates(string message = "")
        {
            foreach (ClientId clientId in _authenticatedClients.ToArray())
                SendCompanyState(clientId, true, message);
        }

        private void SendCompanyState(ClientId targetId, bool success, string message)
        {
            if (!_players.TryGetValue(targetId, out PlayerInfo? player))
                return;

            CompanyRegistry.CompanyRecord current = _companies.GetForPlayer(player.Name);
            CompanyRegistry.CompanyRecord[] publicCompanies = _companies.Companies
                .Where(c => !c.IsSolo)
                .OrderBy(c => c.Name)
                .ToArray();
            CompanyRegistry.CompanyRecord[] allCompanies = _companies.Companies.ToArray();
            var memberPairs = allCompanies
                .SelectMany(company => company.Members.Select(member => (member, company.Id)))
                .OrderBy(pair => pair.member)
                .ToArray();

            var state = new CompanyStateMessage
            {
                Success = success,
                Message = message,
                CurrentCompanyId = current.Id,
                CurrentCompanyName = current.Name,
                IsOwner = current.Owner.Equals(player.Name, StringComparison.OrdinalIgnoreCase),
                IsSolo = current.IsSolo,
                CompanyIds = publicCompanies.Select(c => c.Id).ToArray(),
                CompanyNames = publicCompanies.Select(c => c.Name).ToArray(),
                CompanyOwners = publicCompanies.Select(c => c.Owner).ToArray(),
                CompanyMemberCounts = publicCompanies.Select(c => c.Members.Count).ToArray(),
                MemberNames = memberPairs.Select(pair => pair.member).ToArray(),
                MemberCompanyIds = memberPairs.Select(pair => pair.Id).ToArray()
            };
            SendTo(targetId, state.Serialise());
        }

        private (bool Success, string Username) ValidateOidcToken(string credential, string requestedName)
        {
            if (!credential.StartsWith("oidc:", StringComparison.Ordinal))
                return (false, requestedName);

            try
            {
                string token = credential["oidc:".Length..];
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                using var request = new HttpRequestMessage(HttpMethod.Get, _config.OidcUserInfoEndpoint);
                request.Headers.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                using HttpResponseMessage response = client.Send(request);
                if (!response.IsSuccessStatusCode) return (false, requestedName);

                using var document = System.Text.Json.JsonDocument.Parse(response.Content.ReadAsStream());
                var root = document.RootElement;
                string username =
                    GetClaim(root, "preferred_username") ??
                    GetClaim(root, "name") ??
                    GetClaim(root, "sub") ??
                    "";
                // The initial join deliberately uses an "Authenticating-<pid>"
                // placeholder. The verified OIDC identity is authoritative and
                // replaces that temporary name after browser approval.
                if (string.IsNullOrWhiteSpace(username))
                    return (false, requestedName);

                var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (root.TryGetProperty("groups", out var groupArray) &&
                    groupArray.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var group in groupArray.EnumerateArray())
                        if (group.GetString() is string value) groups.Add(value);

                bool allowed = _config.OidcAllowedGroups.Length == 0 ||
                    _config.OidcAllowedGroups.Any(groups.Contains);
                return (allowed, username);
            }
            catch (Exception ex)
            {
                ServerLogger.Log($"OIDC validation error: {ex.Message}");
                return (false, requestedName);
            }
        }

        private static string? GetClaim(System.Text.Json.JsonElement root, string name) =>
            root.TryGetProperty(name, out var value) &&
            value.ValueKind == System.Text.Json.JsonValueKind.String
                ? value.GetString()
                : null;
        
        /// <summary>
        /// Check for clients that haven't authenticated within the timeout period.
        /// Kicks them if they haven't sent a valid password.
        /// </summary>
        private void CheckAuthTimeouts()
        {
            if (_pendingAuth.Count == 0) return;
            
            var now = DateTime.UtcNow;
            var toKick = new List<ClientId>();
            
            foreach (var kvp in _pendingAuth)
            {
                if ((now - kvp.Value).TotalSeconds > AUTH_TIMEOUT_SECONDS)
                {
                    toKick.Add(kvp.Key);
                }
            }
            
            foreach (var clientId in toKick)
            {
                string playerName = _players.TryGetValue(clientId, out var info) ? info.Name : "Unknown";
                ServerConsole.Warning($"Auth timeout for {playerName} - kicking");
                ServerLogger.Log($"Auth timeout for {playerName}");
                
                var kickMsg = new DisplayChatMessage("[Server] Browser authentication timed out.");
                SendTo(clientId, kickMsg.Serialise());
                
                var peer = _connections.FirstOrDefault(p => p.ClientId == clientId);
                if (peer != null)
                {
                    _instance.CloseConnection(peer.Address, true);
                }
                
                _pendingAuth.Remove(clientId);
                _authenticatedClients.Remove(clientId);
                _players.Remove(clientId);
                _playerIPs.Remove(clientId);
            }
        }

        private void BroadcastPlayersUpdate()
        {
            var msg = new PlayerRosterMessage(
                _players.Where(player => IsAuthenticated(player.Key))
                    .Select(player => player.Value.Name)
                    .OrderBy(name => name)
                    .ToArray());
            BroadcastToAll(msg.Serialise());
        }

        private List<KeyValuePair<ClientId, PlayerInfo>> CreatePlayerList() =>
            _players.Where(player => IsAuthenticated(player.Key)).Select(player =>
                new KeyValuePair<ClientId, PlayerInfo>(
                    player.Key, new PlayerInfo(player.Value.Name))).ToList();

        private static JoinGameResponseMessage CreateJoinResponse(
            bool accepted,
            string message,
            List<KeyValuePair<ClientId, PlayerInfo>> players)
        {
            // KSA's public constructor invokes its XML universe serializer.
            // The dedicated Wine process never sends universe data and that
            // dynamic serializer can fatally crash the CLR finalizer thread.
            var response = (JoinGameResponseMessage)Activator.CreateInstance(
                typeof(JoinGameResponseMessage), nonPublic: true)!;
            response.Accepted = accepted;
            response.Message = message;
            response.IsDedicated = true;
            response.Players = players;
            typeof(JoinGameResponseMessage)
                .GetField("_data", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(response, new byte[] { 0 });
            return response;
        }

        private unsafe void OnPeerConnected(Packet* packet)
        {
            var peer = new ConnectedPeer(packet->Guid);
            _connections.Add(peer);
            ServerConsole.Network($"Peer connected: {peer.ClientId}");
        }

        private unsafe void OnPeerDisconnected(Packet* packet)
        {
            var clientId = ClientId.FromGuid(packet->Guid);
            var peer = _connections.FirstOrDefault(p => p.ClientId == clientId);
            
            if (peer != null)
            {
                _connections.Remove(peer);
                
                if (_players.TryGetValue(clientId, out var playerInfo))
                {
                    ServerConsole.PlayerLeave(playerInfo.Name);
                    ServerLogger.Log($"Player disconnected: {playerInfo.Name}");
                    _players.Remove(clientId);
                    _playerIPs.Remove(clientId);
                    _pendingAuth.Remove(clientId);
                    _authenticatedClients.Remove(clientId);
                    BroadcastPlayersUpdate();
                }
            }
        }

        private void SendTo(ClientId targetId, ReadOnlySpan<byte> data)
        {
            var peer = _connections.FirstOrDefault(p => p.ClientId == targetId);
            if (peer == null) return;
            
            _instance.Send(data, PacketPriority.HighPriority, 
                PacketReliability.ReliableOrdered, 0, peer.Address, false);
        }

        private void BroadcastToAll(ReadOnlySpan<byte> data)
        {
            _instance.Send(data, PacketPriority.HighPriority, 
                PacketReliability.ReliableOrdered, 0, 
                new AddressOrGUID(RakNetGUID.UNASSIGNED_RAKNET_GUID), true);
        }

        private unsafe void RelayToOthers(
            ClientId senderId, byte* data, int length,
            PacketReliability reliability = PacketReliability.ReliableOrdered,
            byte orderingChannel = 0)
        {
            ReadOnlySpan<byte> span = new ReadOnlySpan<byte>(data, length);
            
            foreach (var peer in _connections)
            {
                if (peer.ClientId != senderId)
                {
                    _instance.Send(span, PacketPriority.HighPriority,
                        reliability, orderingChannel, peer.Address, false);
                }
            }
        }

        public void Stop()
        {
            _running = false;
            if (_instanceCreated)
            {
                _instance.Shutdown(1000, 0);
                Thread.Sleep(100);
                _instance.Dispose();
                _instanceCreated = false;
            }
            _connections.Clear();
            _players.Clear();
            _playerIPs.Clear();
            ServerConsole.Info("Server stopped.");
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
