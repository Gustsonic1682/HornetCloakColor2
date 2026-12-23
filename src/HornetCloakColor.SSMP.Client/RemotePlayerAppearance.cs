using HornetCloakColor.Shared;
using HornetCloakColor.SSMP.Server;

namespace HornetCloakColor.SSMP.Client
{
    /// <summary>Server identity outlives a scene. Never retain a pooled Unity body here.</summary>
    internal sealed class RemotePlayerAppearance
    {
        private uint _revision;
        private bool _departed;
        internal CloakNetAppearance? Cloak { get; private set; }
        internal CloakColor? Username { get; private set; }
        internal bool UsernameTinted { get; set; }

        internal void Connect() => _departed = false;

        internal void Disconnect()
        {
            _departed = true;
            Cloak = null;
            Username = null;
            UsernameTinted = false;
        }

        internal bool TryApply(PlayerCosmeticsDeltaPacket update, bool snapshot = false)
        {
            // A live update can overtake PlayerConnect on ID reuse. Don't consume its
            // revision until connected, so a retry or catch-up snapshot can apply it.
            // A late join snapshot still fences off the prior occupant's revision.
            if (_departed && !snapshot) return false;
            if (update.Revision != 0)
            {
                if (update.Revision <= _revision) return false;
                _revision = update.Revision;
            }
            if (_departed) return false;

            if ((update.Flags & CosmeticsFlags.HasCloak) != 0)
                Cloak = update.Cloak;
            if ((update.Flags & CosmeticsFlags.HasUsername) != 0)
                Username = update.HasCustomUsernameTint ? update.UsernameColor : null;
            return true;
        }
    }
}
