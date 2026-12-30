namespace RSBot.Bridge.TestDashboard;

internal sealed record DashboardInput(
    string Key,
    string Label,
    string Type = "text",
    bool Required = true,
    string? DefaultValue = null,
    string[]? Options = null,
    string? Help = null
);

internal sealed record DashboardTest(
    string Id,
    string Section,
    string Title,
    string Command,
    string Expected,
    DashboardInput[] Inputs,
    bool Destructive = false,
    string? ExecuteCommand = null,
    bool RequiresClickConfirmation = false
);

internal static class DashboardTestCatalog
{
    internal static readonly string[] Sections =
    [
        "1. Connection and security",
        "2. Window and shutdown",
        "3. Client and login",
        "4. Settings",
        "5. Reversible actions",
        "6. Destructive actions — last",
    ];

    internal static readonly string[] NoteOptions =
    [
        "Confirmed in game",
        "Reply matched expectation",
        "Reply did not match expectation",
        "State could not be observed",
        "Skipped for safety",
        "Response uncertain — do not retry",
        "Not applicable",
    ];

    private static readonly List<DashboardTest> Tests = Build();
    private static readonly Dictionary<string, DashboardTest> ById = Tests.ToDictionary(
        test => test.Id,
        StringComparer.Ordinal
    );

    internal static IReadOnlyList<DashboardTest> All => Tests;

    internal static bool TryGet(string id, out DashboardTest test) => ById.TryGetValue(id, out test!);

    private static List<DashboardTest> Build()
    {
        var tests = new List<DashboardTest>();
        const string connection = "1. Connection and security";
        const string window = "2. Window and shutdown";
        const string client = "3. Client and login";
        const string settings = "4. Settings";
        const string reversible = "5. Reversible actions";
        const string destructive = "6. Destructive actions — last";

        Add(
            tests,
            connection,
            "Read bot status",
            "getStatus",
            "A successful bounded status reply proves the bridge responded; inspect identity/state locally."
        );
        Add(
            tests,
            connection,
            "Read session status",
            "getSessionStatus",
            "A successful session snapshot; it must not contain credentials, email codes, or CAPTCHA data."
        );
        Add(
            tests,
            connection,
            "Read server information",
            "getServerInformation",
            "A bounded server summary, if a session is joined."
        );
        Add(
            tests,
            window,
            "Show application window",
            "showWindow",
            "The application window becomes visible; confirm visually."
        );
        Add(
            tests,
            window,
            "Hide application window",
            "hideWindow",
            "The application window hides using the existing UI behavior; confirm visually."
        );
        Add(
            tests,
            window,
            "Show application window again",
            "showWindow",
            "The application window is visible again; confirm visually."
        );
        Add(
            tests,
            window,
            "Shutdown application (disruptive)",
            "shutdown",
            "The app acknowledges and exits. Use only when ready to restart; this interrupts the dashboard's target.",
            requiresClickConfirmation: true
        );

        Add(
            tests,
            client,
            "Read session before client checks",
            "getSessionStatus",
            "Session state is returned without secrets."
        );
        Add(tests, client, "Show game client", "showClient", "Client window becomes visible; confirm visually.");
        Add(tests, client, "Hide game client", "hideClient", "Client window hides; confirm visually.");
        Add(
            tests,
            client,
            "Show game client again",
            "showClient",
            "Client window becomes visible again; confirm visually."
        );
        Add(
            tests,
            client,
            "Start client (only if none is active)",
            "startClient",
            "The local client starts if allowed; confirm its actual state before continuing."
        );
        Add(
            tests,
            client,
            "Read session after client start",
            "getSessionStatus",
            "Session snapshot reflects the client transition."
        );
        Add(
            tests,
            client,
            "Start clientless mode (prepared disposable session only)",
            "startClientless",
            "Session enters clientless mode if prepared; confirm locally."
        );
        Add(
            tests,
            client,
            "Switch to clientless mode",
            "switchToClientless",
            "Session reflects clientless mode; confirm locally."
        );
        Add(
            tests,
            client,
            "Start login using the locally saved account",
            "startLogin",
            "Login begins with locally saved settings; credentials are never entered in this dashboard."
        );
        Add(
            tests,
            client,
            "Select available character",
            "selectCharacter",
            "Selects the exact available character; confirm in game. The name is masked and not exported.",
            [Secret("characterName", "Character name")]
        );
        Add(
            tests,
            client,
            "Submit pending email-code response",
            "submitPromptResponse",
            "Only respond to the expected pending email-code prompt. Code and prompt ID are masked and excluded from reports.",
            [Secret("promptId", "Prompt ID"), Secret("response", "Email code")]
        );
        Add(
            tests,
            client,
            "Read final session state",
            "getSessionStatus",
            "Snapshot reflects the resulting session; confirm locally."
        );

        foreach (
            var command in new[]
            {
                ("getProfileStatus", "Read profile status"),
                ("getBotbaseStatus", "Read botbase status"),
                ("getGeneralSettings", "Read general settings"),
                ("getTrainingSettings", "Read training settings"),
                ("getSkillSettings", "Read skill settings"),
                ("getProtectionSettings", "Read protection settings"),
                ("getInventory", "Read inventory"),
                ("getPickupSettings", "Read pickup settings"),
                ("getShoppingSettings", "Read shopping settings"),
                ("getPartyStatus", "Read party status"),
                ("getQuestStatus", "Read quest status"),
                ("getMapStatus", "Read map status"),
                ("getLureSettings", "Read Lure settings"),
                ("getTradeSettings", "Read Trade settings"),
                ("getAlchemySettings", "Read Alchemy settings"),
                ("getStatisticsStatus", "Read statistics"),
                ("getMultiCharacterStatus", "Read multi-character status"),
                ("getCommandCenterStatus", "Read Command Center status"),
                ("getPythonPluginStatus", "Read Python plugin status"),
                ("getRecentLogs", "Read recent logs"),
            }
        )
            Add(
                tests,
                settings,
                command.Item2,
                command.Item1,
                "Bounded read reply only. Confirm displayed values locally; sensitive names and log/chat content are redacted."
            );

        Add(
            tests,
            settings,
            "Set one training boolean (configuration only)",
            "setTrainingSetting",
            "A successful reply means accepted, not applied; verify in UI and restore the original value.",
            [Setting("attackWeakerFirst", "Setting key", ["attackWeakerFirst"]), BooleanValue("Value")]
        );
        Add(
            tests,
            settings,
            "Set one skill range (configuration only)",
            "setSkillSetting",
            "A successful reply means accepted, not applied; verify and restore.",
            [Setting("resRadius", "Setting key", ["resRadius"]), NumberValue("Value", "100")]
        );
        Add(
            tests,
            settings,
            "Set one protection boolean (configuration only)",
            "setProtectionSetting",
            "A successful reply means accepted, not applied; verify and restore.",
            [Setting("useHpPotions", "Setting key", ["useHpPotions"]), BooleanValue("Value")]
        );
        Add(
            tests,
            settings,
            "Set one pickup boolean (configuration only)",
            "setPickupSetting",
            "A successful reply means accepted, not applied; verify and restore.",
            [Setting("pickupGold", "Setting key", ["pickupGold"]), BooleanValue("Value")]
        );
        Add(
            tests,
            settings,
            "Select an existing profile",
            "selectProfile",
            "Profile selection is applied only if the exact profile exists; verify and restore the original profile.",
            [Secret("profileName", "Exact profile name")]
        );
        Add(
            tests,
            settings,
            "Select a botbase (does not execute it)",
            "selectBotbase",
            "Selection only; this does not start the botbase.",
            [new("botbaseName", "Botbase name", "text", true, "RSBot.Training")]
        );
        Add(
            tests,
            settings,
            "Set current-position Lure center",
            "setLureCenter",
            "Settings-only change; verify the saved center and restore if needed."
        );
        Add(
            tests,
            settings,
            "Set a bounded Lure radius",
            "setLureSetting",
            "Settings-only change; verify in UI and restore.",
            [Setting("radius", "Setting key", ["radius"]), NumberValue("Value", "35")]
        );
        Add(
            tests,
            settings,
            "Set one Lure attack toggle",
            "setLureSetting",
            "Settings-only change; verify in UI and restore.",
            [Setting("useNormalAttack", "Setting key", ["useNormalAttack"]), BooleanValue("Value")]
        );
        Add(
            tests,
            settings,
            "Set Trade buy-goods toggle",
            "setTradeSetting",
            "Settings-only change; verify in UI and restore.",
            [Setting("buyGoods", "Setting key", ["buyGoods"]), BooleanValue("Value")]
        );
        Add(
            tests,
            settings,
            "Set bounded Trade goods quantity",
            "setTradeSetting",
            "Settings-only change; verify in UI and restore.",
            [Setting("buyGoodsQuantity", "Setting key", ["buyGoodsQuantity"]), NumberValue("Value", "24")]
        );
        Add(
            tests,
            settings,
            "Set bounded Trade transport distance",
            "setTradeSetting",
            "Settings-only change; verify in UI and restore.",
            [Setting("maxTransportDistance", "Setting key", ["maxTransportDistance"]), NumberValue("Value", "50")]
        );
        Add(
            tests,
            settings,
            "Select safe saved Trade route-list index",
            "setTradeSetting",
            "Selects a consistent saved entry only; it does not execute a route.",
            [Setting("selectedRouteListIndex", "Setting key", ["selectedRouteListIndex"]), NumberValue("Value", "0")]
        );

        Add(
            tests,
            reversible,
            "Toggle quest tracking",
            "setQuestTracking",
            "A successful reply means accepted only; verify the exact quest and restore its original tracking state.",
            [Secret("setting", "Active quest ID"), BooleanValue("Value")]
        );
        Add(
            tests,
            reversible,
            "Select one controlled visible monster",
            "selectTarget",
            "One current live nearby target selected once; verify in game.",
            [Secret("setting", "Controlled target name")]
        );
        Add(
            tests,
            reversible,
            "Move a small safe offset",
            "moveCharacter",
            "Movement was requested once; verify position and never repeat after an uncertain reply.",
            [NumberSetting("Small X offset", "1"), NumberValue("Small Y offset", "1")]
        );
        Add(
            tests,
            reversible,
            "Cast one safe learned buff",
            "castSkill",
            "One eligible skill was requested; verify in game and do not retry if uncertain.",
            [Secret("setting", "Learned safe skill ID")]
        );
        Add(
            tests,
            reversible,
            "Set one party share boolean",
            "setPartySetting",
            "Configuration accepted only; verify and restore the original value.",
            [Setting("expAutoShare", "Setting key", ["expAutoShare", "itemAutoShare"]), BooleanValue("Value")]
        );
        Add(
            tests,
            reversible,
            "Invite one controlled visible player",
            "invitePartyMember",
            "One exact controlled target invite requested; verify party state.",
            [Secret("setting", "Controlled test player")]
        );
        Add(
            tests,
            reversible,
            "Leave a controlled disposable party",
            "leaveParty",
            "Leaves the current party. Use only a controlled disposable party; confirm in game."
        );
        Add(
            tests,
            reversible,
            "Read party matching page",
            "getPartyMatchingPage",
            "Returns the current page. Do not join an uncontrolled party.",
            [NumberSetting("Page", "0")]
        );
        Add(
            tests,
            reversible,
            "Join one controlled matching party",
            "joinMatchingParty",
            "Join requested only for a fresh selection ID; verify party state.",
            [Secret("setting", "Fresh controlled-party selection ID")]
        );
        Add(
            tests,
            reversible,
            "Send controlled non-global chat",
            "sendChat",
            "Externally visible message sent at most once; verify with controlled recipient. Text is masked and never exported.",
            [
                new(
                    "chatType",
                    "Non-global channel",
                    "select",
                    true,
                    "Party",
                    ["All", "Party", "Guild", "Union", "Academy", "Stall"]
                ),
                Secret("recipient", "Controlled recipient", required: false),
                Secret("message", "Disposable test text"),
            ]
        );
        Add(
            tests,
            reversible,
            "Watch received chat events",
            "getStatus",
            "Use the event panel to observe permitted chatReceived metadata; bodies and names are redacted."
        );

        AddDestructive(
            tests,
            destructive,
            "Abandon one disposable active quest",
            "prepareQuestAbandon",
            "abandonQuest",
            "setting",
            "Exact active quest ID",
            "Only if permanent abandonment is acceptable. Bridge confirmation plus your separate Execute click required."
        );
        AddDestructive(
            tests,
            destructive,
            "Delete one exact unselected non-Default profile",
            "prepareProfileDelete",
            "deleteProfile",
            "profileName",
            "Profile name",
            "Removes a list entry; it does not delete user data. Choose only disposable state."
        );
        AddDestructive(
            tests,
            destructive,
            "Kick one controlled disposable party member",
            "preparePartyKick",
            "kickPartyMember",
            "setting",
            "Controlled exact member",
            "Only with a disposable party and current character as leader."
        );
        AddDestructive(
            tests,
            destructive,
            "Spend one disposable STR/INT point",
            "prepareStatPoint",
            "spendStatPoint",
            "setting",
            "Strength or intelligence",
            "Cannot be refunded. Use one disposable point only.",
            ["strength", "intelligence"]
        );
        AddDestructive(
            tests,
            destructive,
            "Use one expendable character-bag item",
            "prepareItemUse",
            "useItem",
            "setting",
            "Safe item slot",
            "Consumes one use. Never retry after an uncertain outcome."
        );
        AddDestructive(
            tests,
            destructive,
            "Drop one expendable full stack",
            "prepareItemDrop",
            "dropItem",
            "setting",
            "Expendable full-stack slot",
            "Permanently loses the entire stack. Never retry."
        );
        AddDestructive(
            tests,
            destructive,
            "Sell one unwanted full stack to selected NPC",
            "prepareItemSell",
            "sellItem",
            "setting",
            "Unwanted full-stack slot",
            "Sells the entire stack. Verify NPC and pre-state; never retry."
        );
        AddDestructive(
            tests,
            destructive,
            "Send one Global message (consumes one scroll)",
            "prepareGlobalChat",
            "sendGlobalChat",
            "chatType",
            "Global channel",
            "Consumes one Global scroll and broadcasts text. Prepare then explicitly click Execute. Message is masked and excluded from report.",
            ["Global"],
            [Secret("message", "Disposable public test text")]
        );
        Add(
            tests,
            destructive,
            "Disconnect disposable session (last)",
            "disconnect",
            "Disconnects the session. Run only if losing the test session is acceptable.",
            requiresClickConfirmation: true
        );
        return tests;
    }

    private static void Add(
        List<DashboardTest> tests,
        string section,
        string title,
        string command,
        string expected,
        DashboardInput[]? inputs = null,
        bool destructive = false,
        bool requiresClickConfirmation = false
    ) =>
        tests.Add(
            new DashboardTest(
                Slug(section, title),
                section,
                title,
                command,
                expected,
                inputs ?? [],
                destructive,
                RequiresClickConfirmation: requiresClickConfirmation
            )
        );

    private static void AddDestructive(
        List<DashboardTest> tests,
        string section,
        string title,
        string prepareCommand,
        string executeCommand,
        string field,
        string inputLabel,
        string expected,
        string[]? options = null,
        DashboardInput[]? extraInputs = null
    )
    {
        var inputs = new List<DashboardInput> { Secret(field, inputLabel, options: options) };
        if (extraInputs != null)
            inputs.AddRange(extraInputs);
        tests.Add(
            new DashboardTest(
                Slug(section, title),
                section,
                title,
                prepareCommand,
                expected,
                inputs.ToArray(),
                true,
                executeCommand
            )
        );
    }

    private static string Slug(string section, string title) =>
        string.Concat(
                (section + "-" + title)
                    .ToLowerInvariant()
                    .Select(character => char.IsLetterOrDigit(character) ? character : '-')
            )
            .Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Aggregate((left, right) => left + "-" + right);

    private static DashboardInput Secret(string key, string label, bool required = true, string[]? options = null) =>
        new(
            key,
            label,
            options == null ? "secret" : "select",
            required,
            options?.FirstOrDefault(),
            options,
            "Masked; not included in exported reports."
        );

    private static DashboardInput Setting(string value, string label, string[] options) =>
        new("setting", label, "select", true, value, options);

    private static DashboardInput BooleanValue(string label) =>
        new("value", label, "select", true, "true", ["true", "false"]);

    private static DashboardInput NumberValue(string label, string defaultValue = "0") =>
        new("value", label, "number", true, defaultValue);

    private static DashboardInput NumberSetting(string label, string defaultValue) =>
        new("setting", label, "number", true, defaultValue);
}
