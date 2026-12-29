using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Plugins;
using RSBot.Party.Bundle;
using RSBot.Party.Bundle.PartyMatching.Objects;
using RSBot.Party.Subscribers;

namespace RSBot.Party
{
    public class PartyPlugin : IPlugin, IBridgePartyMatchingProvider
    {
        public string InternalName => "RSBot.Party";
        public static PartyPlugin Instance { get; private set; }
        public PartyManager Manager { get; private set; }

        public async Task<BridgePartyMatchingPage> GetFreshPageAsync(byte page, CancellationToken cancellationToken)
        {
            if (!Game.Ready || Game.Player == null || Container.PartyMatching == null)
                return new BridgePartyMatchingPage { Error = "Party matching is not ready." };

            var proxy = Kernel.Proxy;
            try
            {
                var result = await Task.Run(() => Container.PartyMatching.RequestPartyList(page), cancellationToken)
                    .ConfigureAwait(false);
                if (!Game.Ready || !ReferenceEquals(proxy, Kernel.Proxy) || result == null || result.Page != page)
                    return new BridgePartyMatchingPage
                    {
                        Error = "The requested party-list page is no longer available.",
                    };

                var entries = result.Parties ?? new System.Collections.Generic.List<PartyEntry>();
                var returned = entries.Take(128).Select(ToBridgePartyMatch).ToArray();
                return new BridgePartyMatchingPage
                {
                    Available = true,
                    Page = result.Page,
                    PageCount = result.PageCount,
                    HasMore = entries.Count > returned.Length,
                    Parties = returned,
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return new BridgePartyMatchingPage { Error = "The fresh party-list request failed." };
            }
        }

        public async Task<BridgePartyJoinResult> JoinFreshPartyAsync(
            byte page,
            uint partyId,
            string expectedLeader,
            string expectedTitle,
            DateTimeOffset selectionExpiresAt,
            CancellationToken cancellationToken
        )
        {
            var player = Game.Player;
            var proxy = Kernel.Proxy;
            if (!CanJoin(player, proxy))
                return new BridgePartyJoinResult
                {
                    Error = "A loaded character, stopped bot, and no current party are required.",
                };
            if (selectionExpiresAt <= DateTimeOffset.UtcNow)
                return new BridgePartyJoinResult { Error = "The party selection expired before revalidation." };
            if (
                partyId == 0
                || !IsSafeIdentity(expectedLeader, 32, allowEmpty: false)
                || !IsSafeIdentity(expectedTitle, 64, allowEmpty: true)
            )
                return new BridgePartyJoinResult { Error = "The selected party identity is invalid." };

            var fresh = await GetFreshPageAsync(page, cancellationToken).ConfigureAwait(false);
            if (!fresh.Available)
                return new BridgePartyJoinResult { Error = fresh.Error ?? "A fresh party listing is unavailable." };

            var matches = (fresh.Parties ?? Array.Empty<BridgePartyMatch>())
                .Where(match =>
                    match.Id == partyId
                    && string.Equals(match.Leader, expectedLeader, StringComparison.Ordinal)
                    && string.Equals(match.Title, expectedTitle, StringComparison.Ordinal)
                    && match.Joinable
                )
                .Take(2)
                .ToArray();
            if (matches.Length != 1)
                return new BridgePartyJoinResult
                {
                    Error = "The selected party changed or is no longer listed on that page.",
                };
            if (selectionExpiresAt <= DateTimeOffset.UtcNow)
                return new BridgePartyJoinResult { Error = "The party selection expired during revalidation." };
            if (!CanJoin(player, proxy))
                return new BridgePartyJoinResult
                {
                    Error = "Character, bot, connection, or party state changed before join.",
                };

            try
            {
                var joined = await Task.Run(
                        () =>
                        {
                            if (
                                selectionExpiresAt <= DateTimeOffset.UtcNow
                                || !CanJoin(player, proxy)
                                || Container.PartyMatching == null
                            )
                                return false;
                            return Container.PartyMatching.Join(partyId);
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return joined
                    ? new BridgePartyJoinResult { Success = true }
                    : new BridgePartyJoinResult { Error = "The server did not accept the party join request." };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return new BridgePartyJoinResult { Error = "The party join request failed." };
            }
        }

        private static bool CanJoin(RSBot.Core.Objects.Player player, object proxy)
        {
            return player != null
                && Game.Ready
                && ReferenceEquals(player, Game.Player)
                && ReferenceEquals(proxy, Kernel.Proxy)
                && Kernel.Bot != null
                && !Kernel.Bot.Running
                && Game.Party?.IsInParty != true
                && Game.Party?.HasPendingRequest != true;
        }

        private static BridgePartyMatch ToBridgePartyMatch(PartyEntry entry)
        {
            var leaderIsSafe = IsSafeIdentity(entry.Leader, 32, allowEmpty: false);
            var titleIsSafe = IsSafeIdentity(entry.Title, 64, allowEmpty: true);
            return new BridgePartyMatch
            {
                Id = entry.Id,
                Leader = BoundText(entry.Leader, 32),
                Title = BoundText(entry.Title, 64),
                Purpose = BoundText(entry.Purpose.ToString(), 32),
                MemberCount = entry.MemberCount,
                MinLevel = entry.MinLevel,
                MaxLevel = entry.MaxLevel,
                Joinable = entry.Id != 0 && leaderIsSafe && titleIsSafe,
            };
        }

        private static bool IsSafeIdentity(string value, int maxLength, bool allowEmpty)
        {
            return (allowEmpty || !string.IsNullOrWhiteSpace(value))
                && value != null
                && value.Length <= maxLength
                && !value.Any(char.IsControl);
        }

        private static string BoundText(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            return new string(value.Where(character => !char.IsControl(character)).Take(maxLength).ToArray());
        }

        public void Initialize()
        {
            PartySubscriber.SubscribeEvents();
            Instance = this;
            Manager = new PartyManager();
        }

        public void OnLoadCharacter() { }
    }
}
