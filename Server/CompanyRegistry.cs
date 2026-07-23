using System.Text.Json;
using System.Text.RegularExpressions;

namespace KSA.Multiplayer.DedicatedServer
{
    public sealed class CompanyRegistry
    {
        public sealed class CompanyRecord
        {
            public string Id { get; set; } = string.Empty;
            public string Name { get; set; } = string.Empty;
            public string Owner { get; set; } = string.Empty;
            public bool IsSolo { get; set; }
            public HashSet<string> Members { get; set; } =
                new(StringComparer.OrdinalIgnoreCase);
        }

        private static readonly Regex ValidName =
            new(@"^[A-Za-z0-9][A-Za-z0-9 _-]{0,31}$", RegexOptions.Compiled);
        private readonly string _path;
        private readonly object _gate = new();
        private readonly List<CompanyRecord> _companies = new();

        public CompanyRegistry(string? path = null)
        {
            _path = path ?? Path.Combine(
                AppContext.BaseDirectory, "logs", "companies.json");
            Load();
        }

        public IReadOnlyList<CompanyRecord> Companies
        {
            get { lock (_gate) return _companies.Select(Clone).ToArray(); }
        }

        public CompanyRecord EnsurePlayer(string playerName)
        {
            lock (_gate)
            {
                CompanyRecord? current = FindForPlayer(playerName);
                if (current != null) return Clone(current);

                var solo = new CompanyRecord
                {
                    Id = "solo:" + playerName.ToLowerInvariant(),
                    Name = playerName,
                    Owner = playerName,
                    IsSolo = true,
                    Members = new HashSet<string>(
                        new[] { playerName }, StringComparer.OrdinalIgnoreCase)
                };
                _companies.Add(solo);
                Save();
                return Clone(solo);
            }
        }

        public (bool Success, string Message) Create(string playerName, string name)
        {
            name = name.Trim();
            lock (_gate)
            {
                if (!ValidName.IsMatch(name))
                    return (false, "Use 1-32 letters, numbers, spaces, _ or -.");
                if (_companies.Any(c =>
                    c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    return (false, "That company name already exists.");

                LeaveCurrent(playerName);
                _companies.Add(new CompanyRecord
                {
                    Id = "company:" + Guid.NewGuid().ToString("N"),
                    Name = name,
                    Owner = playerName,
                    IsSolo = false,
                    Members = new HashSet<string>(
                        new[] { playerName }, StringComparer.OrdinalIgnoreCase)
                });
                Save();
                return (true, $"Created company {name}.");
            }
        }

        public (bool Success, string Message) Join(string playerName, string idOrName)
        {
            lock (_gate)
            {
                CompanyRecord? target = _companies.FirstOrDefault(c =>
                    !c.IsSolo && (c.Id.Equals(idOrName, StringComparison.OrdinalIgnoreCase) ||
                    c.Name.Equals(idOrName, StringComparison.OrdinalIgnoreCase)));
                if (target == null) return (false, "Company not found.");
                if (target.Members.Contains(playerName))
                    return (true, $"Already a member of {target.Name}.");

                LeaveCurrent(playerName);
                target.Members.Add(playerName);
                Save();
                return (true, $"Joined company {target.Name}.");
            }
        }

        public (bool Success, string Message) GoSolo(string playerName)
        {
            lock (_gate)
            {
                LeaveCurrent(playerName);
                EnsurePlayer(playerName);
                return (true, "You are now operating as a solo company.");
            }
        }

        public CompanyRecord GetForPlayer(string playerName) => EnsurePlayer(playerName);

        private CompanyRecord? FindForPlayer(string playerName) =>
            _companies.FirstOrDefault(c => c.Members.Contains(playerName));

        private void LeaveCurrent(string playerName)
        {
            CompanyRecord? current = FindForPlayer(playerName);
            if (current == null) return;

            current.Members.Remove(playerName);
            if (current.Members.Count == 0)
            {
                _companies.Remove(current);
            }
            else if (current.Owner.Equals(playerName, StringComparison.OrdinalIgnoreCase))
            {
                current.Owner = current.Members.OrderBy(m => m).First();
            }
        }

        private void Load()
        {
            if (!File.Exists(_path)) return;
            try
            {
                var loaded = JsonSerializer.Deserialize<List<CompanyRecord>>(
                    File.ReadAllText(_path)) ?? new();
                foreach (CompanyRecord company in loaded)
                {
                    company.Members = new HashSet<string>(
                        company.Members ?? new(), StringComparer.OrdinalIgnoreCase);
                    if (!string.IsNullOrWhiteSpace(company.Id))
                        _companies.Add(company);
                }
            }
            catch (Exception ex)
            {
                ServerLogger.Log($"Company registry load failed: {ex.Message}");
            }
        }

        private void Save()
        {
            try
            {
                string? directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                File.WriteAllText(_path, JsonSerializer.Serialize(
                    _companies, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                ServerLogger.Log($"Company registry save failed: {ex.Message}");
            }
        }

        private static CompanyRecord Clone(CompanyRecord source) => new()
        {
            Id = source.Id,
            Name = source.Name,
            Owner = source.Owner,
            IsSolo = source.IsSolo,
            Members = new HashSet<string>(
                source.Members, StringComparer.OrdinalIgnoreCase)
        };
    }
}
