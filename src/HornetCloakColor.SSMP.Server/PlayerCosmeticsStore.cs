using System.Collections.Concurrent;
using System.Collections.Generic;
using HornetCloakColor.Shared;

namespace HornetCloakColor.SSMP.Server
{
    /// <summary>
    /// Thread-safe authoritative server-side cosmetics store.
    /// </summary>
    public sealed class PlayerCosmeticsStore
    {
        private readonly ConcurrentDictionary<ushort, CloakNetAppearance> _cloaks = new();
        private readonly ConcurrentDictionary<ushort, CloakColor> _usernameTints = new();

        public IReadOnlyDictionary<ushort, CloakNetAppearance> Cloaks => _cloaks;
        public IReadOnlyDictionary<ushort, CloakColor> UsernameTints => _usernameTints;

        public void ApplyDelta(ushort playerId, PlayerCosmeticsDeltaPacket delta)
        {
            if ((delta.Flags & CosmeticsFlags.HasCloak) != 0)
                _cloaks[playerId] = delta.Cloak;

            if ((delta.Flags & CosmeticsFlags.HasUsername) != 0)
            {
                if (delta.HasCustomUsernameTint)
                    _usernameTints[playerId] = delta.UsernameColor;
                else
                    _usernameTints.TryRemove(playerId, out _);
            }
        }

        public CosmeticsSnapshotPacket BuildSnapshotExcluding(ushort recipientId)
        {
            var snapshot = new CosmeticsSnapshotPacket();
            var playerIds = new HashSet<ushort>();
            foreach (var id in _cloaks.Keys)
                if (id != recipientId) playerIds.Add(id);
            foreach (var id in _usernameTints.Keys)
                if (id != recipientId) playerIds.Add(id);

            foreach (var id in playerIds)
            {
                var flags = CosmeticsFlags.None;
                var entry = new PlayerCosmeticsDeltaPacket { PlayerId = id };

                if (_cloaks.TryGetValue(id, out var cloak))
                {
                    flags |= CosmeticsFlags.HasCloak;
                    entry.Cloak = cloak;
                }

                if (_usernameTints.TryGetValue(id, out var usernameColor))
                {
                    flags |= CosmeticsFlags.HasUsername;
                    entry.HasCustomUsernameTint = true;
                    entry.UsernameColor = usernameColor;
                }

                if (flags != CosmeticsFlags.None)
                {
                    entry.Flags = flags;
                    snapshot.Entries.Add(entry);
                }
            }

            return snapshot;
        }

        public void RemovePlayer(ushort playerId)
        {
            _cloaks.TryRemove(playerId, out _);
            _usernameTints.TryRemove(playerId, out _);
        }

        public void Clear()
        {
            _cloaks.Clear();
            _usernameTints.Clear();
        }
    }
}
