namespace RSBot.Bridge.TestDashboard;

internal sealed record DashboardFailure(string Code, string Reason);

internal static class DashboardFailureClassifier
{
    internal static DashboardFailure FromBridgeReply(string command, string? bridgeError)
    {
        var error = bridgeError?.Trim() ?? string.Empty;
        if (error.Length == 0)
            return new DashboardFailure(
                "BRIDGE_REJECTED",
                "The bridge rejected the command but supplied no usable error reason."
            );

        if (Contains(error, "Stop the bot before"))
            return new DashboardFailure(
                "BOT_MUST_BE_STOPPED",
                "The bot must be stopped before changing this setting. No setting change was confirmed."
            );
        if (Contains(error, "A loaded character is required"))
            return new DashboardFailure("CHARACTER_REQUIRED", "Load a character in the bot before running this test.");
        if (Contains(error, "Player settings could not be saved"))
            return new DashboardFailure(
                "SETTINGS_SAVE_FAILED",
                "The bot could not confirm saving the setting; its persisted state is unconfirmed."
            );
        if (Contains(error, "Could not apply player setting"))
            return new DashboardFailure(
                "UI_DISPATCH_FAILED",
                "The bot window did not apply the setting. Check that its UI is responsive, then retest once."
            );
        if (Contains(error, "value must be true or false"))
            return new DashboardFailure("BOOLEAN_VALUE_INVALID", "The bridge requires the value true or false.");

        return command switch
        {
            "setPickupSetting" => ClassifyPickup(error),
            "castSkill" => ClassifyCastSkill(error),
            "setPartySetting" => ClassifyPartySetting(error),
            "invitePartyMember" => ClassifyInvite(error),
            "joinMatchingParty" => ClassifyJoin(error),
            "sendChat" => ClassifyChat(error),
            _ => new DashboardFailure(
                "BRIDGE_REJECTED",
                "The bridge rejected this command. The detailed bridge text is withheld because it may contain private values."
            ),
        };
    }

    internal static DashboardFailure ResponseUncertain { get; } =
        new(
            "RESPONSE_UNCERTAIN",
            "The pipe closed, timed out, or was canceled while waiting for a reply. The command may have been dispatched; inspect the game and do not retry."
        );

    private static DashboardFailure ClassifyPickup(string error)
    {
        if (Contains(error, "Unsupported pickup setting"))
            return new DashboardFailure("PICKUP_SETTING_UNSUPPORTED", "The requested pickup setting is not supported.");
        return GenericSettingFailure(error);
    }

    private static DashboardFailure ClassifyCastSkill(string error)
    {
        if (Contains(error, "setting must be a learned skill ID"))
            return new DashboardFailure("SKILL_ID_INVALID", "Use the numeric ID of a learned skill.");
        if (Contains(error, "value must be omitted for self or a current party member ID"))
            return new DashboardFailure(
                "SKILL_TARGET_INVALID",
                "The target must be omitted for self or be a current party member ID."
            );
        if (Contains(error, "Character, connection, life, or action state"))
            return new DashboardFailure(
                "CHARACTER_NOT_READY",
                "Casting requires a connected, living character in an allowed action state with no active vehicle, exchange, or scroll state."
            );
        if (Contains(error, "Only a learned, ready non-attack buff"))
            return new DashboardFailure(
                "BUFF_PRECONDITION_FAILED",
                "The skill must be learned, ready, non-attack, and valid for the selected self or party target."
            );
        if (Contains(error, "Skill or target state changed"))
            return new DashboardFailure(
                "SKILL_STATE_CHANGED",
                "Skill, target, or character state changed before dispatch; the bridge did not retry."
            );
        if (Contains(error, "Skill cast failed"))
            return new DashboardFailure(
                "SKILL_CAST_FAILED",
                "The bridge could not confirm the single skill-cast request."
            );
        return new DashboardFailure(
            "SKILL_REJECTED",
            "The skill request was rejected; confirm its ID and the character, readiness, target, and action-state preconditions."
        );
    }

    private static DashboardFailure ClassifyPartySetting(string error)
    {
        if (Contains(error, "Party setting is not allowlisted"))
            return new DashboardFailure("PARTY_SETTING_UNSUPPORTED", "The party setting key is not supported.");
        return GenericSettingFailure(error);
    }

    private static DashboardFailure ClassifyInvite(string error)
    {
        if (Contains(error, "Stop the bot before inviting"))
            return new DashboardFailure("BOT_MUST_BE_STOPPED", "Stop the bot before inviting a party member.");
        if (Contains(error, "current party must be active"))
            return new DashboardFailure(
                "INVITE_PRECONDITION_FAILED",
                "This character must lead an active party that currently allows invitations."
            );
        if (Contains(error, "already in the current party"))
            return new DashboardFailure("INVITEE_ALREADY_IN_PARTY", "The target is already in the current party.");
        if (Contains(error, "Current visible players are unavailable"))
            return new DashboardFailure(
                "VISIBLE_PLAYERS_UNAVAILABLE",
                "The bridge could not read the current visible-player list."
            );
        if (Contains(error, "not currently visible"))
            return new DashboardFailure(
                "INVITEE_NOT_VISIBLE",
                "The exact target must currently be visible in the game world."
            );
        if (Contains(error, "ambiguous among visible players"))
            return new DashboardFailure(
                "INVITEE_AMBIGUOUS",
                "More than one visible target matched; use one unique visible target."
            );
        if (Contains(error, "Target player name is invalid"))
            return new DashboardFailure("INVITEE_INPUT_INVALID", "The target field was empty, malformed, or too long.");
        return new DashboardFailure(
            "INVITE_REJECTED",
            "The invite was rejected. Check that the bot is stopped, this character leads an invite-enabled party, and the exact target is uniquely visible."
        );
    }

    private static DashboardFailure ClassifyJoin(string error)
    {
        if (Contains(error, "Party selection is invalid, expired, or already used"))
            return new DashboardFailure(
                "PARTY_SELECTION_STALE",
                "Get a fresh party-matching page and use one current, unused selection ID within 30 seconds."
            );
        if (Contains(error, "Party matching is not available"))
            return new DashboardFailure(
                "PARTY_MATCHING_UNAVAILABLE",
                "The party-matching provider is not available in this bot instance."
            );
        if (Contains(error, "A loaded character, stopped bot, and no current party are required"))
            return new DashboardFailure(
                "PARTY_JOIN_PRECONDITION_FAILED",
                "Join requires a loaded character, stopped bot, and no current party or pending join request."
            );
        if (Contains(error, "The party selection expired"))
            return new DashboardFailure(
                "PARTY_SELECTION_EXPIRED",
                "The one-use listing expired; fetch a fresh page and select again."
            );
        if (Contains(error, "selected party changed or is no longer listed"))
            return new DashboardFailure(
                "PARTY_SELECTION_CHANGED",
                "The listing changed during revalidation; fetch a new page and verify the controlled target."
            );
        if (Contains(error, "server did not accept the party join request"))
            return new DashboardFailure(
                "PARTY_JOIN_NOT_ACCEPTED",
                "The server did not accept the join request; verify current party state before any new attempt."
            );
        if (Contains(error, "state changed before join"))
            return new DashboardFailure(
                "PARTY_STATE_CHANGED",
                "Character, connection, bot, or party state changed before the join request."
            );
        if (Contains(error, "party-list request failed") || Contains(error, "party-list page is no longer available"))
            return new DashboardFailure(
                "PARTY_LIST_REFRESH_FAILED",
                "The party list could not be freshly revalidated; request a new page before considering another join."
            );
        return new DashboardFailure(
            "PARTY_JOIN_REJECTED",
            "The matching provider rejected the join. Check that the listing is current and joinable, then inspect party state."
        );
    }

    private static DashboardFailure ClassifyChat(string error)
    {
        if (Contains(error, "Windows UI synchronization context is unavailable"))
            return new DashboardFailure("WINDOW_DISPATCH_UNAVAILABLE", "The bot's Windows UI thread is unavailable.");
        if (Contains(error, "A connected character is required to send chat"))
            return new DashboardFailure(
                "CHARACTER_NOT_CONNECTED",
                "Chat requires a loaded character connected to the agent server."
            );
        if (Contains(error, "Chat type is not allowed"))
            return new DashboardFailure("CHAT_TYPE_NOT_ALLOWED", "This chat channel is not allowed by the bridge.");
        if (Contains(error, "Global chat requires"))
            return new DashboardFailure(
                "GLOBAL_CHAT_REQUIRES_CONFIRMATION",
                "Global chat requires the separate one-use confirmation flow."
            );
        if (Contains(error, "Chat could not be sent"))
            return new DashboardFailure(
                "CHAT_DISPATCH_REJECTED",
                "The bot UI did not confirm dispatch of the chat request."
            );
        return new DashboardFailure(
            "CHAT_REJECTED",
            "Chat was rejected. Check the connection, allowed channel, and any channel-specific prerequisites."
        );
    }

    private static DashboardFailure GenericSettingFailure(string error)
    {
        if (Contains(error, "not allowlisted"))
            return new DashboardFailure("SETTING_UNSUPPORTED", "The requested setting key is not supported.");
        return new DashboardFailure(
            "SETTING_REJECTED",
            "The setting was rejected. Check the selected key, value, loaded character, and stopped-bot precondition."
        );
    }

    private static bool Contains(string text, string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase);
}
