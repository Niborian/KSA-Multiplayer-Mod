using System;
using System.Collections.Generic;
using KSA.Mods.Multiplayer.Messages;

namespace KSA.Mods.Multiplayer
{
    public sealed class CompanyManager
    {
        public sealed record CompanyInfo(
            string Id, string Name, string Owner, int MemberCount);

        private readonly NetworkManager _network;
        private readonly List<CompanyInfo> _companies = new();
        private readonly Dictionary<string, string> _memberCompanies =
            new(StringComparer.OrdinalIgnoreCase);

        public string CurrentCompanyId { get; private set; } = string.Empty;
        public string CurrentCompanyName { get; private set; } = string.Empty;
        public bool IsOwner { get; private set; }
        public bool IsSolo { get; private set; } = true;
        public string StatusMessage { get; private set; } = string.Empty;
        public IReadOnlyList<CompanyInfo> Companies => _companies;

        public CompanyManager(NetworkManager network)
        {
            _network = network;
            NetworkPatches.OnCompanyStateReceived += OnCompanyStateReceived;
        }

        public void Refresh() => Send(CompanyCommandMessage.Refresh);
        public void Create(string name) => Send(CompanyCommandMessage.Create, name);
        public void Join(string companyId) => Send(CompanyCommandMessage.Join, companyId);
        public void Leave() => Send(CompanyCommandMessage.Leave);
        public void GoSolo() => Send(CompanyCommandMessage.Solo);

        public string? GetCompanyName(string playerName)
        {
            if (!_memberCompanies.TryGetValue(playerName, out string? companyId))
                return null;
            if (companyId.StartsWith("solo:", StringComparison.Ordinal))
                return "Solo";
            foreach (CompanyInfo company in _companies)
                if (company.Id == companyId)
                    return company.Name;
            return null;
        }

        public bool IsMemberOfCurrentCompany(string playerName) =>
            !string.IsNullOrEmpty(CurrentCompanyId) &&
            _memberCompanies.TryGetValue(playerName, out string? companyId) &&
            companyId == CurrentCompanyId;

        public void Reset()
        {
            CurrentCompanyId = string.Empty;
            CurrentCompanyName = string.Empty;
            IsOwner = false;
            IsSolo = true;
            StatusMessage = string.Empty;
            _companies.Clear();
            _memberCompanies.Clear();
        }

        private void Send(byte action, string value = "")
        {
            _network.SendMessageToAll(new CompanyCommandMessage(action, value));
        }

        private void OnCompanyStateReceived(CompanyStateMessage state)
        {
            CurrentCompanyId = state.CurrentCompanyId;
            CurrentCompanyName = state.CurrentCompanyName;
            IsOwner = state.IsOwner;
            IsSolo = state.IsSolo;
            StatusMessage = state.Message;

            _companies.Clear();
            int companyCount = Math.Min(
                Math.Min(state.CompanyIds.Length, state.CompanyNames.Length),
                Math.Min(state.CompanyOwners.Length, state.CompanyMemberCounts.Length));
            for (int i = 0; i < companyCount; i++)
            {
                _companies.Add(new CompanyInfo(
                    state.CompanyIds[i], state.CompanyNames[i],
                    state.CompanyOwners[i], state.CompanyMemberCounts[i]));
            }

            _memberCompanies.Clear();
            int memberCount = Math.Min(
                state.MemberNames.Length, state.MemberCompanyIds.Length);
            for (int i = 0; i < memberCount; i++)
                _memberCompanies[state.MemberNames[i]] = state.MemberCompanyIds[i];
        }
    }
}
