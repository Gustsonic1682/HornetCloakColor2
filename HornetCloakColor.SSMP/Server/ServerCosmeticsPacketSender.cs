using System;
using System.Collections.Generic;
using HornetCloakColor.Shared;
using SSMP.Api.Server;
using SSMP.Api.Server.Networking;
using SSMP.Logging;
using SSMP.Networking.Packet;

namespace HornetCloakColor.Server
{
    /// <summary>
    /// Central outbound cosmetics traffic: <see cref="IServerAddonNetworkSender{T}.SendCollectionData"/>
    /// for fan-out and join snapshots; <see cref="IServerAddonNetworkSender{T}.SendSingleData"/> for rules.
    /// Every send is guarded per recipient so a single mid-disconnect player cannot abort broadcasts
    /// to the rest of the lobby.
    /// </summary>
    internal static class ServerCosmeticsPacketSender
    {
        private static IServerAddonNetworkSender<PacketId>? _sender;
        private static ILogger? _logger;

        internal static void Init(IServerAddonNetworkSender<PacketId> sender, ILogger? logger = null)
        {
            _sender = sender;
            _logger = logger;
        }

        internal static void LogWarn(string msg)
        {
            if (_logger != null)
                _logger.Warn(msg);
            else
                Console.Error.WriteLine($"[Warn : HornetCloakColor] {msg}");
        }

        internal static void SendUsernameRulesTo(ushort recipientId, bool customUsernameColorsOverrideTeamColors)
        {
            var sender = _sender;
            if (sender == null) return;

            TrySendSingle(
                sender,
                PacketId.ServerUsernameColorRules,
                new ServerUsernameColorRulesPacket
                {
                    CustomUsernameColorsOverrideTeamColors = customUsernameColorsOverrideTeamColors,
                },
                recipientId);
        }

        internal static void SendAllOtherPlayersCloaksTo(ushort recipientId, PlayerCosmeticsTracker tracker)
        {
            var sender = _sender;
            if (sender == null) return;

            foreach (var kvp in tracker.Cloaks)
            {
                if (kvp.Key == recipientId) continue;

                TrySendCollection(
                    sender,
                    PacketId.CloakColorUpdate,
                    new CloakColorPacket
                    {
                        PlayerId = kvp.Key,
                        Color = kvp.Value.Color,
                        TextureSaturationCenti = kvp.Value.TextureSaturationCenti,
                    },
                    recipientId);
            }
        }

        internal static void SendAllOtherPlayersUsernameTintsTo(ushort recipientId, PlayerCosmeticsTracker tracker)
        {
            var sender = _sender;
            if (sender == null) return;

            foreach (var kvp in tracker.UsernameTints)
            {
                if (kvp.Key == recipientId) continue;

                TrySendCollection(
                    sender,
                    PacketId.UsernameColorUpdate,
                    new UsernameColorPacket
                    {
                        PlayerId = kvp.Key,
                        Color = kvp.Value,
                        HasCustomUsernameTint = true,
                    },
                    recipientId);
            }
        }

        internal static void BroadcastCloakToOthers(
            ushort senderId,
            WireCloakAppearance appearance,
            IReadOnlyCollection<IServerPlayer> players)
        {
            var sender = _sender;
            if (sender == null) return;

            foreach (var other in players)
            {
                if (other.Id == senderId) continue;

                TrySendCollection(
                    sender,
                    PacketId.CloakColorUpdate,
                    new CloakColorPacket
                    {
                        PlayerId = senderId,
                        Color = appearance.Color,
                        TextureSaturationCenti = appearance.TextureSaturationCenti,
                    },
                    other.Id);
            }
        }

        internal static void BroadcastUsernameTintToOthers(
            ushort senderId,
            WireRgb color,
            bool hasCustomUsernameTint,
            IReadOnlyCollection<IServerPlayer> players)
        {
            var sender = _sender;
            if (sender == null) return;

            foreach (var other in players)
            {
                if (other.Id == senderId) continue;

                TrySendCollection(
                    sender,
                    PacketId.UsernameColorUpdate,
                    new UsernameColorPacket
                    {
                        PlayerId = senderId,
                        Color = color,
                        HasCustomUsernameTint = hasCustomUsernameTint,
                    },
                    other.Id);
            }
        }

        private static void TrySendSingle(
            IServerAddonNetworkSender<PacketId> sender,
            PacketId packetId,
            IPacketData data,
            ushort recipientId)
        {
            try
            {
                sender.SendSingleData(packetId, data, recipientId);
            }
            catch (Exception ex)
            {
                LogWarn($"HornetCloakColor: failed to send {packetId} to player {recipientId} ({ex.GetType().Name}: {ex.Message}).");
            }
        }

        private static void TrySendCollection<TPacketData>(
            IServerAddonNetworkSender<PacketId> sender,
            PacketId packetId,
            TPacketData data,
            ushort recipientId)
            where TPacketData : IPacketData, new()
        {
            try
            {
                sender.SendCollectionData(packetId, data, recipientId);
            }
            catch (Exception ex)
            {
                LogWarn($"HornetCloakColor: failed to send {packetId} to player {recipientId} ({ex.GetType().Name}: {ex.Message}).");
            }
        }
    }
}
