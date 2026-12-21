using System;
using HornetCloakColor.Client;
using HornetCloakColor.Shared;
using HornetCloakColor.SSMP.Server;
using SSMP.Api.Client;
using SSMP.Api.Client.Networking;

namespace HornetCloakColor.SSMP.Client
{
    /// <summary>
    /// Instance-scoped outbound cosmetics sender for <see cref="ClientAddon"/>.
    /// Sends unified v2 <see cref="PlayerCosmeticsDeltaPacket"/> payloads.
    /// </summary>
    internal sealed class ClientCosmeticsSender
    {
        private readonly IClientApi _api;
        private readonly IClientAddonNetworkSender<PacketId> _sender;
        private readonly ICloakRuntimeHost _host;

        internal ClientCosmeticsSender(
            IClientApi api,
            IClientAddonNetworkSender<PacketId> sender,
            ICloakRuntimeHost host)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        internal void TrySendCloakUpdate(CloakNetAppearance appearance)
        {
            if (!_api.NetClient.IsConnected) return;

            TrySendDelta(new PlayerCosmeticsDeltaPacket
            {
                Flags = CosmeticsFlags.HasCloak,
                Cloak = appearance,
            });
        }

        internal void TrySendUsernameUpdate(bool hasCustomUsernameTint, CloakColor color)
        {
            if (!_api.NetClient.IsConnected) return;

            TrySendDelta(new PlayerCosmeticsDeltaPacket
            {
                Flags = CosmeticsFlags.HasUsername,
                HasCustomUsernameTint = hasCustomUsernameTint,
                UsernameColor = hasCustomUsernameTint ? color : CloakColor.Default,
            });
        }

        internal void TrySendFullLocalState(
            CloakNetAppearance cloak,
            bool hasCustomUsernameTint,
            CloakColor usernameColor)
        {
            if (!_api.NetClient.IsConnected) return;

            TrySendDelta(new PlayerCosmeticsDeltaPacket
            {
                Flags = CosmeticsFlags.HasCloak | CosmeticsFlags.HasUsername,
                Cloak = cloak,
                HasCustomUsernameTint = hasCustomUsernameTint,
                UsernameColor = hasCustomUsernameTint ? usernameColor : CloakColor.Default,
            });
        }

        private void TrySendDelta(PlayerCosmeticsDeltaPacket packet)
        {
            try
            {
                _sender.SendSingleData(PacketId.CosmeticsDelta, packet);
            }
            catch (Exception ex)
            {
                _host.LogWarn($"SSMP client send failed ({ex.GetType().Name}: {ex.Message}).");
            }
        }
    }
}
