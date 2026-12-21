using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HornetCloakColor.Shared;
using HornetCloakColor.SSMP.Server;
using SSMP.Math;
using SSMP.Networking.Packet;
using SSMP.Networking.Packet.Data;
using Xunit;

namespace HornetCloakColor.Tests
{
    public class SsmpNetworkingTests
    {
        [Fact]
        public void CosmeticsDeltaPacket_RoundTripsCombinedCloakAndUsername()
        {
            var sent = new PlayerCosmeticsDeltaPacket
            {
                PlayerId = 42,
                Revision = 7,
                Flags = CosmeticsFlags.HasCloak | CosmeticsFlags.HasUsername,
                Cloak = new CloakNetAppearance(new CloakColor(56, 170, 90), 135),
                HasCustomUsernameTint = true,
                UsernameColor = new CloakColor(255, 128, 64),
            };

            Assert.True(sent.IsReliable);
            Assert.False(sent.DropReliableDataIfNewerExists);

            var wire = new MemoryPacket();
            sent.WriteData(wire);

            var received = new PlayerCosmeticsDeltaPacket();
            received.ReadData(wire.Rewind());

            Assert.Equal(PlayerCosmeticsDeltaPacket.CurrentProtocolVersion, received.ProtocolVersion);
            Assert.Equal((ushort)42, received.PlayerId);
            Assert.Equal((uint)7, received.Revision);
            Assert.Equal(CosmeticsFlags.HasCloak | CosmeticsFlags.HasUsername, received.Flags);
            Assert.Equal(sent.Cloak, received.Cloak);
            Assert.True(received.HasCustomUsernameTint);
            Assert.Equal(sent.UsernameColor, received.UsernameColor);
        }

        [Fact]
        public void CosmeticsDeltaPacket_SanitizesUnknownFlagsAndReportsInvalidProtocolVersion()
        {
            var sent = new PlayerCosmeticsDeltaPacket
            {
                ProtocolVersion = 99,
                PlayerId = 5,
                Revision = 3,
                Flags = CosmeticsFlags.HasCloak | (CosmeticsFlags)0x80,
                Cloak = new CloakNetAppearance(new CloakColor(1, 2, 3), 100),
            };

            var wire = new MemoryPacket();
            sent.WriteData(wire);

            var received = new PlayerCosmeticsDeltaPacket();
            received.ReadData(wire.Rewind());

            Assert.False(received.IsValidVersion);
            Assert.Equal(CosmeticsFlags.HasCloak, received.Flags);
        }

        [Fact]
        public void CosmeticsDeltaPacket_RoundTripsCloakOnlyAndUsernameClear()
        {
            var cloakOnly = new PlayerCosmeticsDeltaPacket
            {
                PlayerId = 3,
                Flags = CosmeticsFlags.HasCloak,
                Cloak = new CloakNetAppearance(new CloakColor(10, 20, 30), 110),
            };

            var wire1 = new MemoryPacket();
            cloakOnly.WriteData(wire1);
            var rx1 = new PlayerCosmeticsDeltaPacket();
            rx1.ReadData(wire1.Rewind());

            Assert.Equal(CosmeticsFlags.HasCloak, rx1.Flags);
            Assert.Equal(cloakOnly.Cloak, rx1.Cloak);
            Assert.False(rx1.HasCustomUsernameTint);

            var clearName = new PlayerCosmeticsDeltaPacket
            {
                PlayerId = 3,
                Flags = CosmeticsFlags.HasUsername,
                HasCustomUsernameTint = false,
            };

            var wire2 = new MemoryPacket();
            clearName.WriteData(wire2);
            var rx2 = new PlayerCosmeticsDeltaPacket();
            rx2.ReadData(wire2.Rewind());

            Assert.Equal(CosmeticsFlags.HasUsername, rx2.Flags);
            Assert.False(rx2.HasCustomUsernameTint);
        }

        [Fact]
        public void CosmeticsSnapshotPacket_RoundTripsBulkPlayersInSinglePacket()
        {
            var store = new PlayerCosmeticsStore();
            store.ApplyDelta(1, new PlayerCosmeticsDeltaPacket
            {
                Flags = CosmeticsFlags.HasCloak | CosmeticsFlags.HasUsername,
                Cloak = new CloakNetAppearance(new CloakColor(220, 56, 72), 100),
                HasCustomUsernameTint = true,
                UsernameColor = new CloakColor(255, 255, 0),
            });
            store.ApplyDelta(2, new PlayerCosmeticsDeltaPacket
            {
                Flags = CosmeticsFlags.HasCloak,
                Cloak = new CloakNetAppearance(new CloakColor(64, 148, 230), 150),
            });
            store.ApplyDelta(3, new PlayerCosmeticsDeltaPacket
            {
                Flags = CosmeticsFlags.HasCloak,
                Cloak = new CloakNetAppearance(new CloakColor(1, 2, 3), 80),
            });

            var snapshot = store.BuildSnapshotExcluding(recipientId: 3);
            Assert.Equal(2, snapshot.Entries.Count);

            var wire = new MemoryPacket();
            snapshot.WriteData(wire);

            var decoded = new CosmeticsSnapshotPacket();
            decoded.ReadData(wire.Rewind());

            Assert.Equal(2, decoded.Entries.Count);
            Assert.Contains(decoded.Entries, e => e.PlayerId == 1 && e.Cloak.Color == new CloakColor(220, 56, 72) && e.HasCustomUsernameTint);
            Assert.Contains(decoded.Entries, e => e.PlayerId == 2 && e.Cloak.Color == new CloakColor(64, 148, 230) && (e.Flags & CosmeticsFlags.HasUsername) != 0 && !e.HasCustomUsernameTint);
        }

        [Fact]
        public void ServerUsernameColorRulesPacket_RoundTripsBinary()
        {
            var sent = new ServerUsernameColorRulesPacket { CustomUsernameColorsOverrideTeamColors = true };
            Assert.True(sent.IsReliable);
            Assert.True(sent.DropReliableDataIfNewerExists);

            var wire = new MemoryPacket();
            sent.WriteData(wire);

            var received = new ServerUsernameColorRulesPacket();
            received.ReadData(wire.Rewind());

            Assert.Equal(ServerUsernameColorRulesPacket.CurrentProtocolVersion, received.ProtocolVersion);
            Assert.True(received.CustomUsernameColorsOverrideTeamColors);
        }

        [Fact]
        public void ClientDeltaCollection_RoundTripsMultiplePlayersWithoutDropping()
        {
            var collection = (PacketDataCollection<PlayerCosmeticsDeltaPacket>)
                PacketFactories.InstantiateForClient(PacketId.CosmeticsDelta);

            collection.DataInstances.Add(new PlayerCosmeticsDeltaPacket
            {
                PlayerId = 1,
                Flags = CosmeticsFlags.HasCloak,
                Cloak = new CloakNetAppearance(new CloakColor(220, 56, 72), 100),
            });
            collection.DataInstances.Add(new PlayerCosmeticsDeltaPacket
            {
                PlayerId = 2,
                Flags = CosmeticsFlags.HasCloak | CosmeticsFlags.HasUsername,
                Cloak = new CloakNetAppearance(new CloakColor(64, 148, 230), 150),
                HasCustomUsernameTint = true,
                UsernameColor = new CloakColor(200, 100, 50),
            });

            Assert.True(collection.IsReliable);
            Assert.False(collection.DropReliableDataIfNewerExists);

            var wire = new MemoryPacket();
            collection.WriteData(wire);

            var decoded = (PacketDataCollection<PlayerCosmeticsDeltaPacket>)
                PacketFactories.InstantiateForClient(PacketId.CosmeticsDelta);
            decoded.ReadData(wire.Rewind());

            Assert.Equal(2, decoded.DataInstances.Count);
            var p1 = Assert.IsType<PlayerCosmeticsDeltaPacket>(decoded.DataInstances[0]);
            var p2 = Assert.IsType<PlayerCosmeticsDeltaPacket>(decoded.DataInstances[1]);
            Assert.Equal((ushort)1, p1.PlayerId);
            Assert.Equal(new CloakColor(220, 56, 72), p1.Cloak.Color);
            Assert.Equal((ushort)2, p2.PlayerId);
            Assert.Equal((byte)150, p2.Cloak.TextureSaturationCenti);
            Assert.Equal(new CloakColor(200, 100, 50), p2.UsernameColor);
        }

        [Fact]
        public void PacketFactories_HandleAllV2Ids()
        {
            Assert.IsType<PlayerCosmeticsDeltaPacket>(PacketFactories.InstantiateForServer(PacketId.CosmeticsDelta));
            Assert.IsType<CosmeticsSnapshotPacket>(PacketFactories.InstantiateForServer(PacketId.CosmeticsSnapshot));
            Assert.IsType<ServerUsernameColorRulesPacket>(PacketFactories.InstantiateForServer(PacketId.ServerUsernameColorRules));

            Assert.IsType<PacketDataCollection<PlayerCosmeticsDeltaPacket>>(PacketFactories.InstantiateForClient(PacketId.CosmeticsDelta));
            Assert.IsType<CosmeticsSnapshotPacket>(PacketFactories.InstantiateForClient(PacketId.CosmeticsSnapshot));
            Assert.IsType<ServerUsernameColorRulesPacket>(PacketFactories.InstantiateForClient(PacketId.ServerUsernameColorRules));
        }

        private sealed class MemoryPacket : IPacket
        {
            private readonly MemoryStream _stream = new();
            private readonly BinaryWriter _writer;
            private readonly BinaryReader _reader;

            public MemoryPacket()
            {
                _writer = new BinaryWriter(_stream, Encoding.UTF8, leaveOpen: true);
                _reader = new BinaryReader(_stream, Encoding.UTF8, leaveOpen: true);
            }

            public MemoryPacket Rewind()
            {
                _writer.Flush();
                _stream.Position = 0;
                return this;
            }

            public void Write(byte value) => _writer.Write(value);
            public void Write(ushort value) => _writer.Write(value);
            public void Write(uint value) => _writer.Write(value);
            public void Write(ulong value) => _writer.Write(value);
            public void Write(sbyte value) => _writer.Write(value);
            public void Write(short value) => _writer.Write(value);
            public void Write(int value) => _writer.Write(value);
            public void Write(long value) => _writer.Write(value);
            public void Write(float value) => _writer.Write(value);
            public void Write(double value) => _writer.Write(value);
            public void Write(bool value) => _writer.Write(value);
            public void Write(string value)
            {
                var bytes = Encoding.UTF8.GetBytes(value);
                _writer.Write((ushort)bytes.Length);
                _writer.Write(bytes);
            }
            public void Write(Vector2 value) { _writer.Write(value.X); _writer.Write(value.Y); }
            public void Write(Vector3 value) { _writer.Write(value.X); _writer.Write(value.Y); _writer.Write(value.Z); }
            public void WriteBitFlag<TEnum>(ISet<TEnum> set) where TEnum : Enum => throw new NotSupportedException();
            public void Write(byte[] values) => _writer.Write(values);

            public byte ReadByte() => _reader.ReadByte();
            public ushort ReadUShort() => _reader.ReadUInt16();
            public uint ReadUInt() => _reader.ReadUInt32();
            public ulong ReadULong() => _reader.ReadUInt64();
            public sbyte ReadSByte() => _reader.ReadSByte();
            public short ReadShort() => _reader.ReadInt16();
            public int ReadInt() => _reader.ReadInt32();
            public long ReadLong() => _reader.ReadInt64();
            public float ReadFloat() => _reader.ReadSingle();
            public double ReadDouble() => _reader.ReadDouble();
            public bool ReadBool() => _reader.ReadBoolean();
            public string ReadString()
            {
                var len = _reader.ReadUInt16();
                return Encoding.UTF8.GetString(_reader.ReadBytes(len));
            }
            public Vector2 ReadVector2() => new(_reader.ReadSingle(), _reader.ReadSingle());
            public Vector3 ReadVector3() => new(_reader.ReadSingle(), _reader.ReadSingle(), _reader.ReadSingle());
            public ISet<TEnum> ReadBitFlag<TEnum>() where TEnum : Enum => throw new NotSupportedException();
            public byte[] ReadBytes(int length) => _reader.ReadBytes(length);
        }
    }
}
