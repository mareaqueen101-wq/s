using System;
using System.Collections.Generic;
using System.Linq;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Event;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects.Party;
using RSBot.Core.Plugins;
using RSBot.Party.Bundle.PartyMatching.Objects;
using RSBot.Party.Subscribers;

namespace RSBot.Party
{
    public class PartyPlugin : IPlugin
    {
        public string InternalName => "RSBot.Party";
        public static PartyPlugin Instance { get; private set; }
        public PartyManager Manager { get; private set; }

        public void Initialize()
        {
            PartySubscriber.SubscribeEvents();
            Instance = this;
            Manager = new PartyManager();

            // Register the instance-side party matching provider backing the
            // get_party_matching IPC command (Configure Character dialog).
            IpcCommandProviders.PartyMatchingList = CapturePartyMatchingList;

            // After the live configuration is (re)loaded/applied, rebuild the shared
            // runtime from the profile. Fires only on unscoped threads (Save() is a
            // no-op while the Configure Character dialog holds its editing scope).
            EventManager.SubscribeEvent("OnSavePlayerConfig", () => Bundle.Container.Refresh());
        }

        public void OnLoadCharacter()
        {
            // Profile -> shared runtime: covers login and the IPC reload_config path so a
            // saved configuration actually takes effect in this process (headless child).
            Bundle.Container.Refresh();
        }

        /// <summary>
        ///     Requests one page of the party matching list from the server through this
        ///     instance's live session and converts it to the IPC payload shape. Returns an
        ///     honest failure payload when there is no session or the server does not answer.
        /// </summary>
        private static IpcPartyMatchingPayload CapturePartyMatchingList(byte page)
        {
            try
            {
                if (!Game.Ready)
                    return new IpcPartyMatchingPayload { Success = false, Message = "No live session." };

                Bundle.Container.Refresh();
                var list = Bundle.Container.PartyMatching?.RequestPartyList(page, allowFallback: true);
                if (list == null)
                    return new IpcPartyMatchingPayload
                    {
                        Success = false,
                        Message = "The server did not return a party list.",
                    };

                var parties = (list.Parties ?? new List<PartyEntry>()).Where(p => p != null).Select(ToEntry).ToList();

                return new IpcPartyMatchingPayload
                {
                    Success = true,
                    Page = list.Page,
                    PageCount = list.PageCount,
                    PartyCount = list.PartyCount,
                    Parties = parties,
                };
            }
            catch (Exception ex)
            {
                return new IpcPartyMatchingPayload { Success = false, Message = ex.Message };
            }
        }

        /// <summary>
        ///     Converts one plugin-internal party entry to the IPC payload shape (values that
        ///     ShowPartyList needs are computed here, where the live packet state exists).
        /// </summary>
        private static IpcPartyEntryInfo ToEntry(PartyEntry p) =>
            new()
            {
                Id = p.Id,
                Leader = p.Leader ?? string.Empty,
                Title = p.Title ?? string.Empty,
                Race = p.Race.ToString(),
                Purpose = p.Purpose.ToString(),
                MemberCount = p.MemberCount,
                MinLevel = p.MinLevel,
                MaxLevel = p.MaxLevel,
                MaxMember = p.Settings?.MaxMember ?? 4,
                SettingsText = p.Settings?.ToString() ?? string.Empty,
            };

        /// <summary>
        ///     Converts a party matching IPC payload (from the edited character's instance)
        ///     into the plugin-internal list shape so the existing rendering path is reused.
        /// </summary>
        internal static PartyList FromPayload(IpcPartyMatchingPayload payload)
        {
            var result = new PartyList
            {
                Page = payload.Page,
                PageCount = payload.PageCount,
                PartyCount = (byte)Math.Min(payload.PartyCount, byte.MaxValue),
                Parties = new List<PartyEntry>(),
            };

            foreach (var entry in payload.Parties ?? new List<IpcPartyEntryInfo>())
            {
                var partyEntry = new PartyEntry
                {
                    Id = entry.Id,
                    Leader = entry.Leader ?? string.Empty,
                    Title = entry.Title ?? string.Empty,
                    MemberCount = (byte)Math.Clamp(entry.MemberCount, 0, byte.MaxValue),
                    MinLevel = (byte)Math.Clamp(entry.MinLevel, 0, byte.MaxValue),
                    MaxLevel = (byte)Math.Clamp(entry.MaxLevel, 0, byte.MaxValue),
                    MaxMember = entry.MaxMember,
                    SettingsText = entry.SettingsText ?? string.Empty,
                    Settings = new PartySettings(),
                };

                if (Enum.TryParse(entry.Race, out ObjectCountry race))
                    partyEntry.Race = race;
                if (Enum.TryParse(entry.Purpose, out PartyPurpose purpose))
                    partyEntry.Purpose = purpose;

                result.Parties.Add(partyEntry);
            }

            return result;
        }
    }
}
