using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using HornetCloakColor.Shared;
using HornetCloakColor.SSMP.Client;
using HornetCloakColor.SSMP.Server;
using SSMP.Api.Command.Server;
using SSMP.Api.Eventing;
using SSMP.Api.Eventing.ServerEvents;
using SSMP.Api.Server;
using SSMP.Api.Server.Networking;
using SSMP.Game;
using SSMP.Game.Settings;
using SSMP.Internals;
using SSMP.Math;
using SSMP.Networking.Packet;
using Xunit;

namespace HornetCloakColor.Tests
{
    public class RegressionReproTests
    {
        [Fact]
        public void ServerBroadcast_SurvivesMidDisconnectExceptionAndDeliversToOtherPlayers()
        {
            var fakeSender = new FakeServerNetworkSender { ThrowOnPlayerId = 2 };
            var sender = new ServerCosmeticsSender(fakeSender);

            var players = new IServerPlayer[]
            {
                new FakeServerPlayer(1),
                new FakeServerPlayer(2),
                new FakeServerPlayer(3),
            };

            var delta = new PlayerCosmeticsDeltaPacket
            {
                Flags = CosmeticsFlags.HasCloak | CosmeticsFlags.HasUsername,
                Cloak = new CloakNetAppearance(new CloakColor(10, 200, 30), 110),
                HasCustomUsernameTint = true,
                UsernameColor = new CloakColor(255, 100, 50),
            };

            var ex = Record.Exception(() => sender.BroadcastDeltaToOthers(senderId: 1, delta, players));

            Assert.Null(ex);
            Assert.Contains((ushort)3, fakeSender.DeliveredDeltaRecipients);
            Assert.DoesNotContain((ushort)1, fakeSender.DeliveredDeltaRecipients);
        }

        [Fact]
        public async Task PlayerCosmeticsStore_IsThreadSafeUnderConcurrentUpdatesAndSnapshots()
        {
            var store = new PlayerCosmeticsStore();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(350));
            Exception? failure = null;

            var writer = Task.Run(() =>
            {
                ushort id = 0;
                while (!cts.IsCancellationRequested)
                {
                    id = (ushort)((id + 1) % 32);
                    store.ApplyDelta(id, new PlayerCosmeticsDeltaPacket
                    {
                        Flags = CosmeticsFlags.HasCloak | CosmeticsFlags.HasUsername,
                        Cloak = new CloakNetAppearance(new CloakColor((byte)id, 100, 200), 100),
                        HasCustomUsernameTint = (id & 1) == 0,
                        UsernameColor = new CloakColor(200, (byte)id, 50),
                    });
                    if (id % 5 == 0)
                        store.RemovePlayer(id);
                }
            });

            var reader = Task.Run(() =>
            {
                try
                {
                    while (!cts.IsCancellationRequested)
                    {
                        var snap = store.BuildSnapshotExcluding(0);
                        _ = snap.Entries.Count;
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                    cts.Cancel();
                }
            });

            await Task.WhenAll(writer, reader);
            Assert.Null(failure);
        }

        [Fact]
        public void ServerAddon_SendsBulkSnapshotOnJoinAndClearsStateOnServerShutdown()
        {
            var api = new FakeServerApi();
            var addon = new HornetCloakColor.SSMP.Server.ServerAddon();
            addon.Initialize(api);

            var p1 = new FakeServerPlayer(1);
            var p2 = new FakeServerPlayer(2);
            api.ServerManagerImpl.AddPlayer(p1);
            api.ServerManagerImpl.AddPlayer(p2);

            api.NetServerImpl.SimulateReceive(
                PacketId.CosmeticsDelta,
                senderId: 1,
                new PlayerCosmeticsDeltaPacket
                {
                    Flags = CosmeticsFlags.HasCloak | CosmeticsFlags.HasUsername,
                    Cloak = new CloakNetAppearance(new CloakColor(10, 20, 30), 125),
                    HasCustomUsernameTint = true,
                    UsernameColor = new CloakColor(99, 88, 77),
                });

            // Joining player receives rules + a single bulk snapshot containing player 1
            var p3 = new FakeServerPlayer(3);
            api.ServerManagerImpl.AddPlayer(p3);
            api.ServerManagerImpl.FirePlayerConnect(p3);

            Assert.Single(api.NetServerImpl.Sender.DeliveredSnapshots, s => s.Recipient == 3 && s.Snapshot.Entries.Count == 1);

            // Host stops server, then starts a fresh session and Player 4 connects -> no stale snapshot
            api.ServerManagerImpl.FireShutdown();
            api.NetServerImpl.Sender.DeliveredSnapshots.Clear();

            var p4 = new FakeServerPlayer(4);
            api.ServerManagerImpl.AddPlayer(p4);
            api.ServerManagerImpl.FirePlayerConnect(p4);

            Assert.Empty(api.NetServerImpl.Sender.DeliveredSnapshots);
        }

        [Fact]
        public void StandaloneHeadlessSsmpServer_LoadsServerAddonWithZeroUnityOrBepInExDependencies()
        {
            var baseDir = AppContext.BaseDirectory;
            var ssmpDll = Path.Combine(baseDir, "SSMP.dll");
            var protocolDll = Path.Combine(baseDir, "HornetCloakColor.Protocol.dll");
            var serverDll = Path.Combine(baseDir, "HornetCloakColor.SSMP.Server.dll");
            Assert.True(File.Exists(ssmpDll), $"Missing {ssmpDll}");
            Assert.True(File.Exists(protocolDll), $"Missing {protocolDll}");
            Assert.True(File.Exists(serverDll), $"Missing {serverDll}");

            var alc = new HeadlessServerLoadContext(ssmpDll, protocolDll, serverDll);
            try
            {
                var ssmpAsm = alc.LoadFromAssemblyPath(ssmpDll);
                var serverAddonBase = ssmpAsm.GetType("SSMP.Api.Server.ServerAddon", throwOnError: true)!;
                var serverAsm = alc.LoadFromAssemblyPath(serverDll);

                // Every type in HornetCloakColor.SSMP.Server must load cleanly without ReflectionTypeLoadException!
                var allTypes = serverAsm.GetTypes();
                var serverAddonType = allTypes.FirstOrDefault(t =>
                    t.IsClass && !t.IsAbstract && t.IsSubclassOf(serverAddonBase));

                Assert.NotNull(serverAddonType);

                var instance = Activator.CreateInstance(serverAddonType!);
                Assert.NotNull(instance);

                var nameProp = serverAddonType!.GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var versionProp = serverAddonType.GetProperty("Version", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                Assert.Equal("HornetCloakColor", nameProp?.GetValue(instance));
                Assert.False(string.IsNullOrWhiteSpace(versionProp?.GetValue(instance) as string));
            }
            finally
            {
                alc.Unload();
            }
        }

        [Fact]
        public void SatelliteAssemblies_ContainNoBaseUnityPlugin_GuaranteeingZeroSoloBepInExErrors()
        {
            var assemblies = new[]
            {
                typeof(CloakColor).Assembly,
                typeof(HornetCloakColor.SSMP.Server.ServerAddon).Assembly,
                typeof(SsmpClientIntegration).Assembly,
            };

            foreach (var asm in assemblies)
            {
                var plugins = asm.GetTypes()
                    .Where(t => typeof(BaseUnityPlugin).IsAssignableFrom(t)
                                || t.GetCustomAttributesData().Any(a => a.AttributeType.Name == "BepInPlugin"))
                    .ToArray();

                Assert.Empty(plugins);
            }
        }

        private sealed class HeadlessServerLoadContext : AssemblyLoadContext
        {
            private readonly string _ssmpDll;
            private readonly string _protocolDll;
            private readonly string _serverDll;

            public HeadlessServerLoadContext(string ssmpDll, string protocolDll, string serverDll)
                : base("HeadlessSSMPServerV2", isCollectible: true)
            {
                _ssmpDll = ssmpDll;
                _protocolDll = protocolDll;
                _serverDll = serverDll;
            }

            protected override Assembly? Load(AssemblyName assemblyName)
            {
                var name = assemblyName.Name ?? "";
                if (name.Equals("SSMP", StringComparison.OrdinalIgnoreCase))
                    return LoadFromAssemblyPath(_ssmpDll);
                if (name.Equals("HornetCloakColor.Protocol", StringComparison.OrdinalIgnoreCase))
                    return LoadFromAssemblyPath(_protocolDll);
                if (name.Equals("HornetCloakColor.SSMP.Server", StringComparison.OrdinalIgnoreCase))
                    return LoadFromAssemblyPath(_serverDll);

                // Strictly block game, core mod, client integration, Unity, and BepInEx assemblies.
                if (name.Equals("HornetCloakColor", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("HornetCloakColor.SSMP.Client", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("BepInEx", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("Assembly-CSharp", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FileNotFoundException($"Blocked in standalone SSMPServer test: {name}");
                }

                return null;
            }
        }

        private sealed class FakeServerNetworkSender : IServerAddonNetworkSender<PacketId>
        {
            public ushort? ThrowOnPlayerId { get; set; }
            public List<ushort> DeliveredDeltaRecipients { get; } = new();
            public List<(ushort Recipient, CosmeticsSnapshotPacket Snapshot)> DeliveredSnapshots { get; } = new();

            public void SendSingleData(PacketId packetId, IPacketData packetData, ushort playerId)
            {
                if (ThrowOnPlayerId == playerId)
                    throw new InvalidOperationException($"Player with ID '{playerId}' is not connected");
                if (packetId == PacketId.CosmeticsSnapshot && packetData is CosmeticsSnapshotPacket snap)
                    DeliveredSnapshots.Add((playerId, snap));
            }

            public void SendSingleData(PacketId packetId, IPacketData packetData, params ushort[] playerIds)
            {
                foreach (var id in playerIds) SendSingleData(packetId, packetData, id);
            }

            public void BroadcastSingleData(PacketId packetId, IPacketData packetData) { }

            public void SendCollectionData<TPacketData>(PacketId packetId, TPacketData packetData, ushort playerId)
                where TPacketData : IPacketData, new()
            {
                if (ThrowOnPlayerId == playerId)
                    throw new InvalidOperationException($"Player with ID '{playerId}' is not connected");
                if (packetId == PacketId.CosmeticsDelta)
                    DeliveredDeltaRecipients.Add(playerId);
            }

            public void SendCollectionData<TPacketData>(PacketId packetId, TPacketData packetData, params ushort[] playerIds)
                where TPacketData : IPacketData, new()
            {
                foreach (var id in playerIds) SendCollectionData(packetId, packetData, id);
            }

            public void BroadcastCollectionData<TPacketData>(PacketId packetId, TPacketData packetData)
                where TPacketData : IPacketData, new() { }

            public void SendChunkData(PacketId packetId, IPacketData packetData, ushort playerId) { }
            public void SendChunkData(PacketId packetId, IPacketData packetData, params ushort[] playerIds) { }
            public void BroadcastChunkData(PacketId packetId, IPacketData packetData) { }
        }

        private sealed class FakeServerNetworkReceiver : IServerAddonNetworkReceiver<PacketId>
        {
            private readonly Dictionary<PacketId, Delegate> _handlers = new();

            public void RegisterPacketHandler(PacketId packetId, Action<ushort> handler) =>
                _handlers[packetId] = handler;

            public void RegisterPacketHandler<TPacketData>(
                PacketId packetId,
                GenericServerPacketHandler<TPacketData> handler)
                where TPacketData : IPacketData =>
                _handlers[packetId] = handler;

            public void DeregisterPacketHandler(PacketId packetId) => _handlers.Remove(packetId);

            public void SimulateReceive<T>(PacketId id, ushort senderId, T packet) where T : IPacketData
            {
                if (_handlers.TryGetValue(id, out var d) && d is GenericServerPacketHandler<T> h)
                    h(senderId, packet);
            }
        }

        private sealed class FakeNetServer : INetServer
        {
            public FakeServerNetworkSender Sender { get; } = new();
            public FakeServerNetworkReceiver Receiver { get; } = new();
            public bool IsStarted => true;

            public IServerAddonNetworkSender<TPacketId> GetNetworkSender<TPacketId>(global::SSMP.Api.Server.ServerAddon addon)
                where TPacketId : Enum => (IServerAddonNetworkSender<TPacketId>)(object)Sender;

            public IServerAddonNetworkReceiver<TPacketId> GetNetworkReceiver<TPacketId>(
                global::SSMP.Api.Server.ServerAddon addon,
                Func<TPacketId, IPacketData> packetInstantiator) where TPacketId : Enum =>
                (IServerAddonNetworkReceiver<TPacketId>)(object)Receiver;

            public void SimulateReceive<T>(PacketId id, ushort senderId, T packet) where T : IPacketData =>
                Receiver.SimulateReceive(id, senderId, packet);
        }

        private sealed class FakeServerManager : IServerManager
        {
            private readonly List<IServerPlayer> _players = new();
            public IReadOnlyCollection<IServerPlayer> Players => _players;
            public IServerSettings ServerSettings => null!;
            public event Action<IServerPlayer>? PlayerConnectEvent;
            public event Action<IServerPlayer>? PlayerDisconnectEvent;
            public event Action<IServerPlayer>? PlayerEnterSceneEvent;
            public event Action<IServerPlayer>? PlayerLeaveSceneEvent;
            public event Action<IServerPlayer, Team>? PlayerTeamChangedEvent;
            public event Action<IPlayerChatEvent>? PlayerChatEvent;
            public event Action? ServerShutdownEvent;

            public void AddPlayer(IServerPlayer p) => _players.Add(p);
            public void FirePlayerConnect(IServerPlayer p) => PlayerConnectEvent?.Invoke(p);
            public void FireShutdown()
            {
                _players.Clear();
                ServerShutdownEvent?.Invoke();
                _ = PlayerDisconnectEvent;
                _ = PlayerEnterSceneEvent;
                _ = PlayerLeaveSceneEvent;
                _ = PlayerTeamChangedEvent;
                _ = PlayerChatEvent;
            }

            public IServerPlayer? GetPlayer(ushort id) => _players.FirstOrDefault(p => p.Id == id);
            public bool TryGetPlayer(ushort id, [MaybeNullWhen(false)] out IServerPlayer player)
            {
                player = GetPlayer(id);
                return player != null;
            }
            public void SendMessage(ushort id, string message) { }
            public void SendMessage(IServerPlayer player, string message) { }
            public void BroadcastMessage(string message) { }
            public void DisconnectPlayer(ushort id, global::SSMP.Networking.Packet.Data.DisconnectReason reason) { }
            public void ApplyServerSettings(ServerSettings settings) { }
        }

        private sealed class FakeServerApi : IServerApi
        {
            public FakeServerManager ServerManagerImpl { get; } = new();
            public FakeNetServer NetServerImpl { get; } = new();
            public IServerManager ServerManager => ServerManagerImpl;
            public INetServer NetServer => NetServerImpl;
            public IServerCommandManager CommandManager => null!;
            public IEventAggregator EventAggregator => null!;
        }

        private sealed class FakeServerPlayer : IServerPlayer
        {
            public FakeServerPlayer(ushort id) => Id = id;
            public ushort Id { get; }
            public string UniqueClientIdentifier => $"127.0.0.1:{Id}";
            public string Username => $"Player{Id}";
            public string CurrentScene => "TestScene";
            public Vector2? Position => Vector2.Zero;
            public bool Scale => true;
            public Vector2? MapPosition => Vector2.Zero;
            public ushort AnimationId => 0;
            public Team Team => Team.None;
            public byte SkinId => 0;
            public CrestType CrestType => CrestType.Hunter;
            public string AuthKey => "";
            public bool IsAuthorized => false;
            public bool HasMapIcon => false;
        }
    }
}
