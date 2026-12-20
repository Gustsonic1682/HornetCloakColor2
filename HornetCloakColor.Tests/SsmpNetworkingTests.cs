using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HornetCloakColor.Server;
using HornetCloakColor.Shared;
using SSMP.Math;
using SSMP.Networking.Packet;
using SSMP.Networking.Packet.Data;
using Xunit;

namespace HornetCloakColor.Tests
{
    public class SsmpNetworkingTests
    {
        [Fact]
        public void CloakColorPacket_RoundTripsBinaryAndDoesNotDropCollectionUpdates()
        {
            var sent = new CloakColorPacket
            {
                PlayerId = 42,
                Color = new CloakColor(56, 170, 90),
                TextureSaturationCenti = 135,
            };

            Assert.True(sent.IsReliable);
            Assert.False(sent.DropReliableDataIfNewerExists);

            var wire = new MemoryPacket();
            sent.WriteData(wire);

            var received = new CloakColorPacket();
            received.ReadData(wire.Rewind());

            Assert.Equal(sent.PlayerId, received.PlayerId);
            Assert.Equal(sent.Color, received.Color);
            Assert.Equal(sent.TextureSaturationCenti, received.TextureSaturationCenti);
        }

        [Fact]
        public void UsernameColorPacket_RoundTripsBinaryAndDoesNotDropCollectionUpdates()
        {
            var sent = new UsernameColorPacket
            {
                PlayerId = 7,
                Color = new CloakColor(255, 255, 255),
                HasCustomUsernameTint = true,
            };

            Assert.True(sent.IsReliable);
            Assert.False(sent.DropReliableDataIfNewerExists);

            var wire = new MemoryPacket();
            sent.WriteData(wire);

            var received = new UsernameColorPacket();
            received.ReadData(wire.Rewind());

            Assert.Equal(sent.PlayerId, received.PlayerId);
            Assert.Equal(sent.Color, received.Color);
            Assert.True(received.HasCustomUsernameTint);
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

            Assert.True(received.CustomUsernameColorsOverrideTeamColors);
        }

        [Fact]
        public void ClientPacketCollection_RoundTripsMultiplePlayersWithoutDropping()
        {
            var collection = (PacketDataCollection<CloakColorPacket>)
                ClientAddonReceivePacketFactory.Instantiate(PacketId.CloakColorUpdate);

            collection.DataInstances.Add(new CloakColorPacket
            {
                PlayerId = 1,
                Color = new CloakColor(220, 56, 72),
                TextureSaturationCenti = 100,
            });
            collection.DataInstances.Add(new CloakColorPacket
            {
                PlayerId = 2,
                Color = new CloakColor(64, 148, 230),
                TextureSaturationCenti = 150,
            });

            Assert.True(collection.IsReliable);
            Assert.False(collection.DropReliableDataIfNewerExists);

            var wire = new MemoryPacket();
            collection.WriteData(wire);

            var decoded = (PacketDataCollection<CloakColorPacket>)
                ClientAddonReceivePacketFactory.Instantiate(PacketId.CloakColorUpdate);
            decoded.ReadData(wire.Rewind());

            Assert.Equal(2, decoded.DataInstances.Count);
            var p1 = Assert.IsType<CloakColorPacket>(decoded.DataInstances[0]);
            var p2 = Assert.IsType<CloakColorPacket>(decoded.DataInstances[1]);
            Assert.Equal((ushort)1, p1.PlayerId);
            Assert.Equal(new CloakColor(220, 56, 72), p1.Color);
            Assert.Equal((ushort)2, p2.PlayerId);
            Assert.Equal((byte)150, p2.TextureSaturationCenti);
        }

        [Fact]
        public void PacketFactories_HandleKnownIds()
        {
            Assert.IsType<CloakColorPacket>(ServerAddonReceivePacketFactory.Instantiate(PacketId.CloakColorUpdate));
            Assert.IsType<UsernameColorPacket>(ServerAddonReceivePacketFactory.Instantiate(PacketId.UsernameColorUpdate));
            Assert.IsType<ServerUsernameColorRulesPacket>(ServerAddonReceivePacketFactory.Instantiate(PacketId.ServerUsernameColorRules));

            Assert.IsType<PacketDataCollection<CloakColorPacket>>(ClientAddonReceivePacketFactory.Instantiate(PacketId.CloakColorUpdate));
            Assert.IsType<PacketDataCollection<UsernameColorPacket>>(ClientAddonReceivePacketFactory.Instantiate(PacketId.UsernameColorUpdate));
            Assert.IsType<ServerUsernameColorRulesPacket>(ClientAddonReceivePacketFactory.Instantiate(PacketId.ServerUsernameColorRules));
        }

        [Fact]
        public void PlayerCosmeticsTracker_TracksAndRemovesPlayers()
        {
            var tracker = new PlayerCosmeticsTracker();
            var appearance = new CloakNetAppearance(new CloakColor(10, 20, 30), 120);
            tracker.SetCloak(5, appearance);
            tracker.SetUsernameTint(5, true, new CloakColor(255, 255, 255));

            Assert.Equal(appearance, tracker.Cloaks[5]);
            Assert.Equal(new CloakColor(255, 255, 255), tracker.UsernameTints[5]);

            tracker.SetUsernameTint(5, false, CloakColor.Default);
            Assert.False(tracker.UsernameTints.ContainsKey(5));

            tracker.RemovePlayer(5);
            Assert.False(tracker.Cloaks.ContainsKey(5));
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
