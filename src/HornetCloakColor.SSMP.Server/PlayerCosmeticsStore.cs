using System.Collections.Generic;
using HornetCloakColor.Shared;

namespace HornetCloakColor.SSMP.Server
{
    /// <summary>
    /// Thread-safe, atomic authoritative server-side cosmetics store.
    /// Assigns a monotonic per-player <see cref="PlayerCosmeticsDeltaPacket.Revision"/> on every mutation
    /// so clients can discard stale retransmitted collection packets or delayed snapshots.
    /// </summary>
    public sealed class PlayerCosmeticsStore
    {
        private struct PlayerState
        {
            public uint Revision;
            public bool HasCloak;
            public CloakNetAppearance Cloak;
            public bool HasUsernameTint;
            public CloakColor UsernameColor;
        }

        private readonly object _gate = new();
        private readonly Dictionary<ushort, PlayerState> _byPlayer = new();

        public PlayerCosmeticsDeltaPacket ApplyDelta(ushort playerId, PlayerCosmeticsDeltaPacket incoming)
        {
            var sanitizedFlags = incoming.Flags & CosmeticsFlags.AllKnown;

            lock (_gate)
            {
                _byPlayer.TryGetValue(playerId, out var state);
                state.Revision++;

                if ((sanitizedFlags & CosmeticsFlags.HasCloak) != 0)
                {
                    state.HasCloak = true;
                    state.Cloak = incoming.Cloak;
                }

                if ((sanitizedFlags & CosmeticsFlags.HasUsername) != 0)
                {
                    state.HasUsernameTint = incoming.HasCustomUsernameTint;
                    state.UsernameColor = incoming.HasCustomUsernameTint
                        ? incoming.UsernameColor
                        : CloakColor.Default;
                }

                _byPlayer[playerId] = state;

                return new PlayerCosmeticsDeltaPacket
                {
                    ProtocolVersion = PlayerCosmeticsDeltaPacket.CurrentProtocolVersion,
                    PlayerId = playerId,
                    Revision = state.Revision,
                    Flags = sanitizedFlags,
                    Cloak = incoming.Cloak,
                    HasCustomUsernameTint = incoming.HasCustomUsernameTint,
                    UsernameColor = incoming.HasCustomUsernameTint ? incoming.UsernameColor : CloakColor.Default,
                };
            }
        }

        public CosmeticsSnapshotPacket BuildSnapshotExcluding(ushort recipientId)
        {
            var snapshot = new CosmeticsSnapshotPacket();
            lock (_gate)
            {
                foreach (var kvp in _byPlayer)
                {
                    if (kvp.Key == recipientId) continue;

                    var state = kvp.Value;
                    var flags = CosmeticsFlags.None;
                    if (state.HasCloak) flags |= CosmeticsFlags.HasCloak;
                    if (state.HasUsernameTint) flags |= CosmeticsFlags.HasUsername;
                    if (flags == CosmeticsFlags.None) continue;

                    snapshot.Entries.Add(new PlayerCosmeticsDeltaPacket
                    {
                        ProtocolVersion = PlayerCosmeticsDeltaPacket.CurrentProtocolVersion,
                        PlayerId = kvp.Key,
                        Revision = state.Revision,
                        Flags = flags,
                        Cloak = state.Cloak,
                        HasCustomUsernameTint = state.HasUsernameTint,
                        UsernameColor = state.UsernameColor,
                    });
                }
            }

            return snapshot;
        }

        public void RemovePlayer(ushort playerId)
        {
            lock (_gate)
            {
                _byPlayer.Remove(playerId);
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                _byPlayer.Clear();
            }
        }
    }
}
