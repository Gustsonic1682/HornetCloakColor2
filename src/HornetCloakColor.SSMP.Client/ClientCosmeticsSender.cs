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
    /// Always sends the complete local cosmetics state (<see cref="CosmeticsFlags.AllKnown"/>) because
    /// SSMP's <c>SendSingleData</c> uses last-write-wins replacement per <see cref="PacketId"/> within a tick
    /// and discards older reliable resends for the same packet ID.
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

        internal void TrySendFullLocalState(
            CloakNetAppearance cloak,
            bool hasCustomUsernameTint,
            CloakColor usernameColor)
        {
            if (!_api.NetClient.IsConnected) return;

            try
            {
                _sender.SendSingleData(
                    PacketId.CosmeticsDelta,
                    new PlayerCosmeticsDeltaPacket
                    {
                        ProtocolVersion = PlayerCosmeticsDeltaPacket.CurrentProtocolVersion,
                        Flags = CosmeticsFlags.AllKnown,
                        Cloak = cloak,
                        HasCustomUsernameTint = hasCustomUsernameTint,
                        UsernameColor = hasCustomUsernameTint ? usernameColor : CloakColor.Default,
                    });
            }
            catch (Exception ex)
            {
                _host.LogWarn($"SSMP client send failed ({ex.GetType().Name}: {ex.Message}).");
            }
        }
    }
}
