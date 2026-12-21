using System.Collections.Concurrent;
using System.Collections.Generic;
using HornetCloakColor.Shared;

namespace HornetCloakColor.Server
{
    /// <summary>
    /// Thread-safe authoritative server-side cosmetics store.
    /// Uses <see cref="ConcurrentDictionary{TKey, TValue}"/> so concurrent UDP packet handlers,
    /// player connect snapshots, disconnects, and server shutdowns never collide.
    /// Uses dependency-free wire types so standalone <c>SSMPServer</c> can run without BepInEx/Unity.
    /// </summary>
    internal sealed class PlayerCosmeticsTracker
    {
        private readonly ConcurrentDictionary<ushort, WireCloakAppearance> _cloaks = new();
        private readonly ConcurrentDictionary<ushort, WireRgb> _usernameTints = new();

        internal IReadOnlyDictionary<ushort, WireCloakAppearance> Cloaks => _cloaks;
        internal IReadOnlyDictionary<ushort, WireRgb> UsernameTints => _usernameTints;

        internal void SetCloak(ushort playerId, WireCloakAppearance appearance) =>
            _cloaks[playerId] = appearance;

        internal void SetUsernameTint(ushort playerId, bool hasCustomTint, WireRgb color)
        {
            if (!hasCustomTint)
                _usernameTints.TryRemove(playerId, out _);
            else
                _usernameTints[playerId] = color;
        }

        internal void RemovePlayer(ushort playerId)
        {
            _cloaks.TryRemove(playerId, out _);
            _usernameTints.TryRemove(playerId, out _);
        }

        internal void Clear()
        {
            _cloaks.Clear();
            _usernameTints.Clear();
        }
    }
}
