using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HornetCloakColor.Client;
using HornetCloakColor.Protocol;
using HornetCloakColor.Shared;
using HornetCloakColor.SSMP.Server;
using SSMP.Api.Client;
using SSMP.Networking.Packet.Data;
using UnityEngine;

namespace HornetCloakColor.SSMP.Client
{
    /// <summary>
    /// SSMP client-side addon (v2 unified protocol).
    /// Handles join snapshots, revision-ordered delta updates, server rules handshake, and remote visuals.
    /// </summary>
    internal sealed class ClientAddon : global::SSMP.Api.Client.ClientAddon
    {
        private static readonly string AddonVersion = ResolveAddonVersion();

        protected override string Name => "HornetCloakColor";
        protected override string Version => AddonVersion;
        public override uint ApiVersion => 1;
        public override bool NeedsNetwork => true;

        private readonly ICloakRuntimeHost _host;
        private readonly Dictionary<ushort, CloakNetAppearance> _remoteCloaks = new();
        private readonly Dictionary<ushort, CloakColor> _remoteUsernames = new();
        private readonly Dictionary<ushort, uint> _lastAppliedRevision = new();
        private readonly HashSet<ushort> _tintedRemoteUsernames = new();

        private IClientApi? _api;
        private ClientCosmeticsSender? _sender;

        private CloakNetAppearance _localCloak = CloakNetAppearance.Default;
        private bool _localUsernameEnabled;
        private CloakColor _localUsernameColor = CloakColor.Default;

        private bool _serverCustomUsernameOverridesTeam;
        private bool _pushedAfterServerReady;

        internal bool TeamsEnabled => _api?.ClientManager.ServerSettings.TeamsEnabled ?? false;
        internal bool ServerCustomUsernameOverridesTeam => _serverCustomUsernameOverridesTeam;
        internal int LocalPlayerTeamOrdinal => _api != null ? (int)_api.ClientManager.PlayerManager.LocalPlayerTeam : 0;

        internal ClientAddon(ICloakRuntimeHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            SyncLocalFromHost();
        }

        public override void Initialize(IClientApi clientApi)
        {
            _api = clientApi;
            _sender = new ClientCosmeticsSender(
                clientApi,
                clientApi.NetClient.GetNetworkSender<PacketId>(this),
                _host);

            var receiver = clientApi.NetClient.GetNetworkReceiver<PacketId>(
                this,
                id => PacketFactories.InstantiateForClient(id, Logger));
            receiver.RegisterPacketHandler<PacketDataCollection<PlayerCosmeticsDeltaPacket>>(
                PacketId.CosmeticsDelta,
                OnCosmeticsDeltaCollection);
            receiver.RegisterPacketHandler<CosmeticsSnapshotPacket>(
                PacketId.CosmeticsSnapshot,
                OnCosmeticsSnapshot);
            receiver.RegisterPacketHandler<ServerUsernameColorRulesPacket>(
                PacketId.ServerUsernameColorRules,
                OnServerUsernameColorRules);

            clientApi.ClientManager.ConnectEvent += OnConnected;
            clientApi.ClientManager.DisconnectEvent += OnDisconnected;
            clientApi.ClientManager.PlayerEnterSceneEvent += OnPlayerEnterScene;
            clientApi.ClientManager.PlayerLeaveSceneEvent += OnPlayerLeaveScene;
            clientApi.ClientManager.PlayerDisconnectEvent += OnPlayerDisconnect;
            clientApi.ClientManager.ServerSettings.ChangeEvent += OnServerSettingsChanged;

            _host.LogInfo("SSMP client addon initialized.");
        }

        internal void SyncLocalCosmetics(CloakNetAppearance cloak, bool usernameEnabled, CloakColor usernameColor)
        {
            _localCloak = cloak;
            _localUsernameEnabled = usernameEnabled;
            _localUsernameColor = usernameEnabled ? usernameColor : CloakColor.Default;
            _sender?.TrySendFullLocalState(_localCloak, _localUsernameEnabled, _localUsernameColor);
        }

        internal CloakColor GetRemoteMapColorOrDefault(ushort playerId) =>
            _remoteCloaks.TryGetValue(playerId, out var a) ? a.Color : CloakColor.Default;

        internal CloakColor? GetRemoteUsernameTintOrNull(ushort playerId) =>
            _remoteUsernames.TryGetValue(playerId, out var c) ? c : null;

        internal bool TryResolveRemotePlayerId(Transform transform, out ushort playerId)
        {
            playerId = 0;
            if (transform == null) return false;

            // SSMP.PlayerManager.SpawnPlayer calls AddNameToPlayer *before* assigning
            // ClientPlayerData.PlayerContainer, so match by ancestor name first.
            const string prefix = SsmpSceneNames.PlayerContainerPrefix;
            for (var p = transform; p != null; p = p.parent)
            {
                var name = p.name;
                if (!name.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                return ushort.TryParse(
                    name.Substring(prefix.Length),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out playerId);
            }

            if (_api == null) return false;
            foreach (var player in _api.ClientManager.Players)
            {
                if (player.PlayerContainer != null && transform.IsChildOf(player.PlayerContainer.transform))
                {
                    playerId = player.Id;
                    return true;
                }
            }

            return false;
        }

        internal void MarkRemoteUsernameTinted(ushort playerId) => _tintedRemoteUsernames.Add(playerId);

        private void OnConnected()
        {
            _pushedAfterServerReady = false;
            _sender?.ResetSequence();
            SyncLocalFromHost();
            _sender?.TrySendFullLocalState(_localCloak, _localUsernameEnabled, _localUsernameColor);
        }

        private void OnDisconnected()
        {
            _remoteCloaks.Clear();
            _remoteUsernames.Clear();
            _lastAppliedRevision.Clear();
            _tintedRemoteUsernames.Clear();
            _host.ClearRemoteMapColors();
            _serverCustomUsernameOverridesTeam = false;
            _pushedAfterServerReady = false;

            SsmpUsernamePatcher.ResetLocalHeroUsernameOnDisconnect(_host);
        }

        private void OnServerSettingsChanged(string _) => RefreshAllUsernameVisuals();

        private void OnPlayerEnterScene(IClientPlayer player)
        {
            var isLocal = IsLocalHeroPlayer(player);

            if (HasLiveSceneBody(player))
            {
                if (_remoteCloaks.TryGetValue(player.Id, out var appearance))
                {
                    _host.ApplyRemoteCloak(
                        player.PlayerObject!,
                        appearance,
                        scheduleReapply: !isLocal);
                }
                else if (!isLocal)
                {
                    // SSMP recycles pooled PlayerContainer/PlayerObject bodies across players; reset to Default
                    // so a player with no cached cosmetics never inherits the previous occupant's cloak.
                    _host.CancelRemoteCloakReapply(player.PlayerObject!);
                    _host.ApplyRemoteCloak(player.PlayerObject!, CloakNetAppearance.Default, scheduleReapply: false);
                }
            }

            if (!isLocal)
                RefreshRemoteUsernameVisual(player.Id);
        }

        private void OnPlayerLeaveScene(IClientPlayer player)
        {
            if (player == null) return;
            if (player.PlayerObject != null && !IsLocalHeroPlayer(player))
                _host.CancelRemoteCloakReapply(player.PlayerObject);
        }

        private void OnPlayerDisconnect(IClientPlayer player)
        {
            if (player == null) return;
            if (player.PlayerObject != null && !IsLocalHeroPlayer(player))
                _host.CancelRemoteCloakReapply(player.PlayerObject);

            _remoteCloaks.Remove(player.Id);
            _remoteUsernames.Remove(player.Id);
            _lastAppliedRevision.Remove(player.Id);
            _tintedRemoteUsernames.Remove(player.Id);
            _host.RemoveRemoteMapColor(player.Id);
        }

        private void OnCosmeticsDeltaCollection(PacketDataCollection<PlayerCosmeticsDeltaPacket> collection)
        {
            if (collection?.DataInstances == null) return;
            foreach (var item in collection.DataInstances)
            {
                if (item is PlayerCosmeticsDeltaPacket delta)
                    ApplyIncomingDelta(delta);
            }
        }

        private void OnCosmeticsSnapshot(CosmeticsSnapshotPacket snapshot)
        {
            if (snapshot == null || !snapshot.IsValidVersion || snapshot.Entries == null) return;
            for (var i = 0; i < snapshot.Entries.Count; i++)
                ApplyIncomingDelta(snapshot.Entries[i]);
        }

        internal void ApplyIncomingDelta(PlayerCosmeticsDeltaPacket delta)
        {
            if (delta == null || !delta.IsValidVersion) return;

            // Reject stale retransmitted collection entries or delayed join snapshots.
            if (delta.Revision != 0
                && _lastAppliedRevision.TryGetValue(delta.PlayerId, out var lastRev)
                && delta.Revision <= lastRev)
            {
                return;
            }

            if (delta.Revision != 0)
                _lastAppliedRevision[delta.PlayerId] = delta.Revision;

            var flags = delta.Flags & CosmeticsFlags.AllKnown;

            if ((flags & CosmeticsFlags.HasCloak) != 0)
            {
                _remoteCloaks[delta.PlayerId] = delta.Cloak;
                _host.SetRemoteMapColor(delta.PlayerId, delta.Cloak.Color);

                var player = _api?.ClientManager.GetPlayer(delta.PlayerId);
                if (HasLiveSceneBody(player) && !IsLocalHeroPlayer(player!))
                    _host.ApplyRemoteCloak(player!.PlayerObject!, delta.Cloak, scheduleReapply: true);
            }

            if ((flags & CosmeticsFlags.HasUsername) != 0)
            {
                if (delta.HasCustomUsernameTint)
                    _remoteUsernames[delta.PlayerId] = delta.UsernameColor;
                else
                    _remoteUsernames.Remove(delta.PlayerId);

                RefreshRemoteUsernameVisual(delta.PlayerId);
            }
        }

        private void OnServerUsernameColorRules(ServerUsernameColorRulesPacket data)
        {
            if (data == null || !data.IsValidVersion) return;

            _serverCustomUsernameOverridesTeam = data.CustomUsernameColorsOverrideTeamColors;
            RefreshAllUsernameVisuals();

            // Deterministic server-ready signal: once the server addon greets us, guarantee our stored
            // local cosmetics were received even if the immediate OnConnected send raced addon registration.
            if (!_pushedAfterServerReady)
            {
                _pushedAfterServerReady = true;
                SyncLocalFromHost();
                _sender?.TrySendFullLocalState(_localCloak, _localUsernameEnabled, _localUsernameColor);
            }
        }

        internal void RefreshAllUsernameVisuals()
        {
            SsmpUsernamePatcher.RefreshLocalHeroUsername(_host, this);

            if (_api == null) return;
            foreach (var player in _api.ClientManager.Players)
            {
                if (!IsLocalHeroPlayer(player))
                    RefreshRemoteUsernameVisual(player.Id);
            }
        }

        internal void RefreshRemoteUsernameVisual(ushort playerId)
        {
            var hasTint = _remoteUsernames.ContainsKey(playerId);
            var wasTintedByUs = _tintedRemoteUsernames.Contains(playerId);

            // Do not overwrite another mod's username color (e.g. SSMP.Essentials) if we never tinted this player.
            if (!hasTint && !wasTintedByUs) return;

            if (_api == null) return;
            if (!_api.ClientManager.TryGetPlayer(playerId, out var player) || player == null) return;

            var container = player.PlayerContainer;
            if (container == null) return;

            var tmp = _host.FindUsernameTmpUnder(container);
            if (tmp == null) return;

            var teamOrdinal = (int)player.Team;
            _host.SetUsernameTmpColor(tmp, ColorPresetCatalog.GetVanillaTeamColor(teamOrdinal).ToUnityColor());

            if (hasTint)
                SsmpUsernamePatcher.ApplyRemoteUsername(_host, this, tmp, playerId, teamOrdinal);
            else
                _tintedRemoteUsernames.Remove(playerId);
        }

        private void SyncLocalFromHost()
        {
            _localCloak = _host.GetLocalCloakAppearance();
            _localUsernameEnabled = !_host.IsLocalUsernameTintDisabled;
            _localUsernameColor = _localUsernameEnabled ? _host.GetLocalUsernameRgb() : CloakColor.Default;
        }

        private static bool HasLiveSceneBody(IClientPlayer? player) =>
            player != null
            && player.IsInLocalScene
            && player.PlayerContainer != null
            && player.PlayerObject != null;

        private static bool IsLocalHeroPlayer(IClientPlayer player)
        {
            var hero = HeroController.SilentInstance;
            return hero != null
                   && player.PlayerObject != null
                   && ReferenceEquals(player.PlayerObject, hero.gameObject);
        }

        private static string ResolveAddonVersion()
        {
            var asm = typeof(ClientAddon).Assembly;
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
