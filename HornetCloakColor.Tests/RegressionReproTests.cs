using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using HornetCloakColor.Server;
using HornetCloakColor.Shared;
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
        public void Repro1_ServerBroadcast_SurvivesMidDisconnectExceptionAndDeliversToOtherPlayers()
        {
            var sender = new FakeServerNetworkSender { ThrowOnPlayerId = 2 };
            ServerCosmeticsPacketSender.Init(sender);

            var players = new IServerPlayer[]
            {
                new FakeServerPlayer(1),
                new FakeServerPlayer(2),
                new FakeServerPlayer(3),
            };

            var ex = Record.Exception(() =>
                ServerCosmeticsPacketSender.BroadcastCloakToOthers(
                    senderId: 1,
                    new WireCloakAppearance(new WireRgb(10, 200, 30), 110),
                    players));

            Assert.Null(ex);
            Assert.Contains((ushort)3, sender.DeliveredCloakRecipients);
            Assert.DoesNotContain((ushort)1, sender.DeliveredCloakRecipients);

            var ex2 = Record.Exception(() =>
                ServerCosmeticsPacketSender.BroadcastUsernameTintToOthers(
                    senderId: 1,
                    new WireRgb(255, 100, 50),
                    hasCustomUsernameTint: true,
                    players));

            Assert.Null(ex2);
            Assert.Contains((ushort)3, sender.DeliveredUsernameRecipients);
        }

        [Fact]
        public async Task Repro2_PlayerCosmeticsTracker_IsThreadSafeUnderConcurrentUpdatesAndSnapshots()
        {
            var tracker = new PlayerCosmeticsTracker();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(350));
            Exception? failure = null;

            var writer = Task.Run(() =>
            {
                ushort id = 0;
                while (!cts.IsCancellationRequested)
                {
                    id = (ushort)((id + 1) % 32);
                    tracker.SetCloak(id, new WireCloakAppearance(new WireRgb((byte)id, 100, 200), 100));
                    tracker.SetUsernameTint(id, (id & 1) == 0, new WireRgb(200, (byte)id, 50));
                    if (id % 5 == 0)
                        tracker.RemovePlayer(id);
                }
            });

            var reader = Task.Run(() =>
            {
                try
                {
                    while (!cts.IsCancellationRequested)
                    {
                        foreach (var kvp in tracker.Cloaks)
                        {
                            _ = kvp.Value;
                        }
                        foreach (var kvp in tracker.UsernameTints)
                        {
                            _ = kvp.Value;
                        }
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
        public void Repro3_ServerAddon_ClearsStateOnServerShutdown()
        {
            var api = new FakeServerApi();
            var addon = new HornetCloakColor.Server.ServerAddon();
            addon.Initialize(api);

            var p1 = new FakeServerPlayer(1);
            var p2 = new FakeServerPlayer(2);
            api.ServerManagerImpl.AddPlayer(p1);
            api.ServerManagerImpl.AddPlayer(p2);

            // Player 1 announces cloak + username
            api.NetServerImpl.SimulateReceive(
                PacketId.CloakColorUpdate,
                senderId: 1,
                new CloakColorPacket { PlayerId = 0, Color = new WireRgb(10, 20, 30), TextureSaturationCenti = 125 });
            api.NetServerImpl.SimulateReceive(
                PacketId.UsernameColorUpdate,
                senderId: 1,
                new UsernameColorPacket { PlayerId = 0, Color = new WireRgb(99, 88, 77), HasCustomUsernameTint = true });

            // Host stops server, then starts a fresh session and Player 3 connects
            api.ServerManagerImpl.FireShutdown();
            api.NetServerImpl.Sender.DeliveredCloakRecipients.Clear();
            api.NetServerImpl.Sender.DeliveredUsernameRecipients.Clear();

            var p3 = new FakeServerPlayer(3);
            api.ServerManagerImpl.AddPlayer(p3);
            api.ServerManagerImpl.FirePlayerConnect(p3);

            Assert.Empty(api.NetServerImpl.Sender.DeliveredCloakRecipients);
            Assert.Empty(api.NetServerImpl.Sender.DeliveredUsernameRecipients);
        }

        [Fact]
        public void Repro4_StandaloneHeadlessSsmpServer_CanLoadAndInitializeServerAddonWithoutBepInExOrUnity()
        {
            var baseDir = AppContext.BaseDirectory;
            var ssmpDll = Path.Combine(baseDir, "SSMP.dll");
            var satelliteDll = Path.Combine(baseDir, "HornetCloakColor.SSMP.dll");
            Assert.True(File.Exists(ssmpDll), $"Missing {ssmpDll}");
            Assert.True(File.Exists(satelliteDll), $"Missing {satelliteDll}");

            var alc = new HeadlessServerLoadContext(ssmpDll, satelliteDll);
            try
            {
                var ssmpAsm = alc.LoadFromAssemblyPath(ssmpDll);
                var serverAddonBase = ssmpAsm.GetType("SSMP.Api.Server.ServerAddon", throwOnError: true)!;
                var satAsm = alc.LoadFromAssemblyPath(satelliteDll);

                Type[] loadableTypes;
                try
                {
                    loadableTypes = satAsm.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    loadableTypes = ex.Types.Where(t => t != null).Cast<Type>().ToArray();
                }

                var serverAddonType = loadableTypes.FirstOrDefault(t =>
                    t.IsClass && !t.IsAbstract && t.IsSubclassOf(serverAddonBase));

                Assert.NotNull(serverAddonType);

                var ctor = serverAddonType!.GetConstructor(Type.EmptyTypes);
                Assert.NotNull(ctor);

                // Constructing and reading Name / Version / ApiVersion must not touch HornetCloakColor.dll, BepInEx, or UnityEngine.
                var instance = ctor!.Invoke(null);
                Assert.NotNull(instance);

                var nameProp = serverAddonType.GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var versionProp = serverAddonType.GetProperty("Version", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                Assert.Equal("HornetCloakColor", nameProp?.GetValue(instance));
                Assert.False(string.IsNullOrWhiteSpace(versionProp?.GetValue(instance) as string));
            }
            finally
            {
                alc.Unload();
            }
        }

        private sealed class HeadlessServerLoadContext : AssemblyLoadContext
        {
            private readonly string _ssmpDll;
            private readonly string _satelliteDll;

            public HeadlessServerLoadContext(string ssmpDll, string satelliteDll)
                : base("HeadlessSSMPServerRepro", isCollectible: true)
            {
                _ssmpDll = ssmpDll;
                _satelliteDll = satelliteDll;
            }

            protected override Assembly? Load(AssemblyName assemblyName)
            {
                var name = assemblyName.Name ?? "";
                if (name.Equals("SSMP", StringComparison.OrdinalIgnoreCase))
                    return LoadFromAssemblyPath(_ssmpDll);
                if (name.Equals("HornetCloakColor.SSMP", StringComparison.OrdinalIgnoreCase))
                    return LoadFromAssemblyPath(_satelliteDll);

                // Explicitly block game / mod / Unity / BepInEx assemblies to simulate standalone SSMPServer.
                if (name.Equals("HornetCloakColor", StringComparison.OrdinalIgnoreCase)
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
            public List<ushort> DeliveredCloakRecipients { get; } = new();
            public List<ushort> DeliveredUsernameRecipients { get; } = new();

            public void SendSingleData(PacketId packetId, IPacketData packetData, ushort playerId)
            {
                if (ThrowOnPlayerId == playerId)
                    throw new InvalidOperationException($"Player with ID '{playerId}' is not connected");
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
                if (packetId == PacketId.CloakColorUpdate)
                    DeliveredCloakRecipients.Add(playerId);
                else if (packetId == PacketId.UsernameColorUpdate)
                    DeliveredUsernameRecipients.Add(playerId);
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

            public IServerAddonNetworkSender<TPacketId> GetNetworkSender<TPacketId>(SSMP.Api.Server.ServerAddon addon)
                where TPacketId : Enum => (IServerAddonNetworkSender<TPacketId>)(object)Sender;

            public IServerAddonNetworkReceiver<TPacketId> GetNetworkReceiver<TPacketId>(
                SSMP.Api.Server.ServerAddon addon,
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
            public void DisconnectPlayer(ushort id, SSMP.Networking.Packet.Data.DisconnectReason reason) { }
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
