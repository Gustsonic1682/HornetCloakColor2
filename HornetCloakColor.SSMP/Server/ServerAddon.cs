using System.Collections.Concurrent;
using System.Reflection;
using HornetCloakColor.Shared;
using SSMP.Api.Server;
using SSMP.Logging;

namespace HornetCloakColor.Server
{
    /// <summary>
    /// SSMP server addon: authoritative cosmetics relay.
    /// Zero dependency on <c>HornetCloakColor.dll</c>, BepInEx, or UnityEngine so this addon
    /// loads and runs cleanly both in-game and on a standalone headless <c>SSMPServer</c>.
    /// </summary>
    public class ServerAddon : SSMP.Api.Server.ServerAddon
    {
        private static readonly string AddonVersion = ResolveAddonVersion();

        protected override string Name => "HornetCloakColor";
        protected override string Version => AddonVersion;
        public override uint ApiVersion => 1;
        public override bool NeedsNetwork => true;

        private readonly PlayerCosmeticsTracker _tracker = new();
        private readonly bool _customUsernameColorsOverrideTeamColors =
            ServerUsernameRulesStore.LoadCustomUsernameColorsOverrideTeamColors();

        /// <summary>
        /// One idempotent replay on first <see cref="IServerManager.PlayerEnterSceneEvent"/> per connection
        /// (covers rare client addon-handshake timing; duplicates are harmless on receivers).
        /// </summary>
        private readonly ConcurrentDictionary<ushort, byte> _sceneCatchUpSent = new();

        private IServerApi? _api;

        public override void Initialize(IServerApi serverApi)
        {
            _api = serverApi;

            var sender = serverApi.NetServer.GetNetworkSender<PacketId>(this);
            ServerCosmeticsPacketSender.Init(sender, Logger);

            var receiver = serverApi.NetServer.GetNetworkReceiver<PacketId>(this, ServerAddonReceivePacketFactory.Instantiate);
            receiver.RegisterPacketHandler<CloakColorPacket>(PacketId.CloakColorUpdate, OnCloakColorUpdate);
            receiver.RegisterPacketHandler<UsernameColorPacket>(PacketId.UsernameColorUpdate, OnUsernameColorUpdate);

            serverApi.ServerManager.PlayerConnectEvent += OnPlayerConnect;
            serverApi.ServerManager.PlayerEnterSceneEvent += OnPlayerEnterSceneFirstCatchUp;
            serverApi.ServerManager.PlayerDisconnectEvent += OnPlayerDisconnect;
            serverApi.ServerManager.ServerShutdownEvent += OnServerShutdown;

            Logger.Info(
                _customUsernameColorsOverrideTeamColors
                    ? "HornetCloakColor: Server addon initialized (custom username colors may override team colors)."
                    : "HornetCloakColor: Server addon initialized (team colors take precedence over custom username colors when teams are used).");
        }

        private void OnPlayerConnect(IServerPlayer player) =>
            PushJoinSnapshotTo(player, "PlayerConnect");

        private void OnPlayerEnterSceneFirstCatchUp(IServerPlayer player)
        {
            if (!_sceneCatchUpSent.TryAdd(player.Id, 0))
                return;

            PushJoinSnapshotTo(player, "first scene catch-up");
        }

        private void PushJoinSnapshotTo(IServerPlayer player, string reason)
        {
            ServerCosmeticsPacketSender.SendUsernameRulesTo(player.Id, _customUsernameColorsOverrideTeamColors);
            ServerCosmeticsPacketSender.SendAllOtherPlayersCloaksTo(player.Id, _tracker);
            ServerCosmeticsPacketSender.SendAllOtherPlayersUsernameTintsTo(player.Id, _tracker);

            Logger.Info($"HornetCloakColor: Cosmetics snapshot ({reason}) -> player {player.Id}.");
        }

        private void OnPlayerDisconnect(IServerPlayer player)
        {
            _tracker.RemovePlayer(player.Id);
            _sceneCatchUpSent.TryRemove(player.Id, out _);
        }

        private void OnServerShutdown()
        {
            _tracker.Clear();
            _sceneCatchUpSent.Clear();
        }

        private void OnCloakColorUpdate(ushort senderId, CloakColorPacket data)
        {
            var appearance = new WireCloakAppearance(data.Color, data.TextureSaturationCenti);
            _tracker.SetCloak(senderId, appearance);

            if (_api == null) return;

            ServerCosmeticsPacketSender.BroadcastCloakToOthers(senderId, appearance, _api.ServerManager.Players);
        }

        private void OnUsernameColorUpdate(ushort senderId, UsernameColorPacket data)
        {
            _tracker.SetUsernameTint(senderId, data.HasCustomUsernameTint, data.Color);

            if (_api == null) return;

            ServerCosmeticsPacketSender.BroadcastUsernameTintToOthers(
                senderId,
                data.Color,
                data.HasCustomUsernameTint,
                _api.ServerManager.Players);
        }

        private static string ResolveAddonVersion()
        {
            var asm = typeof(ServerAddon).Assembly;
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                var plus = info.IndexOf('+');
                return plus > 0 ? info.Substring(0, plus) : info;
            }

            var v = asm.GetName().Version;
            return v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
        }
    }
}
