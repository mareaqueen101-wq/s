using System;
using System.Linq;
using System.Windows.Forms;
using RSBot.Alchemy.Bot;
using RSBot.Alchemy.Bundle.Attribute;
using RSBot.Alchemy.Bundle.Enhance;
using RSBot.Alchemy.Bundle.Magic;
using RSBot.Alchemy.Subscriber;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.Core.Plugins;

namespace RSBot.Alchemy;

public class AlchemyBase : IBotbase, IBridgeReadOnlySettingsProvider
{
    public static bool IsActive => Kernel.Bot.Running && Kernel.Bot.Botbase.Name == "RSBot.Alchemy";

    public string Name => "RSBot.Alchemy";

    public Area Area => new();

    public object CaptureBridgeReadOnlySettings()
    {
        var botbase = Globals.Botbase;
        if (botbase == null)
            return new
            {
                statusKnown = false,
                selectedEngine = (string)null,
                configuration = (object)null,
            };

        var engine = Enum.IsDefined(botbase.AlchemyEngine) ? botbase.AlchemyEngine.ToString() : "unknown";
        object configuration = botbase.AlchemyEngine switch
        {
            AlchemyEngine.Enhance when botbase.EnhanceBundleConfig is { } enhance => CaptureEnhanceConfiguration(
                enhance
            ),
            AlchemyEngine.Magic when botbase.MagicBundleConfig is { } magic => CaptureMagicConfiguration(magic),
            AlchemyEngine.Attribute when botbase.AttributeBundleConfig is { } attribute =>
                CaptureAttributeConfiguration(attribute),
            _ => null,
        };

        return new
        {
            statusKnown = true,
            selectedEngine = engine,
            configurationAvailable = configuration != null,
            configuration,
        };
    }

    private static object CaptureEnhanceConfiguration(EnhanceBundleConfig config)
    {
        var elixirs = CountBounded(config.Elixirs, 128);
        return new
        {
            targetConfigured = config.Item != null,
            maxOptLevel = config.MaxOptLevel,
            config.StopIfLuckyPowderEmpty,
            config.UseImmortalStones,
            config.UseAstralStones,
            config.UseSteadyStones,
            config.UseLuckyStones,
            selectedElixirCount = elixirs.Count,
            selectedElixirsHasMore = elixirs.HasMore,
        };
    }

    private static object CaptureMagicConfiguration(MagicBundleConfig config)
    {
        var stones = config.MagicStones;
        return new
        {
            targetConfigured = config.Item != null,
            selectedMagicStoneCount = Math.Min(stones?.Count ?? 0, 128),
            selectedMagicStonesHasMore = (stones?.Count ?? 0) > 128,
        };
    }

    private static object CaptureAttributeConfiguration(AttributeBundleConfig config)
    {
        var attributes =
            config.Attributes?.Take(33).ToArray() ?? Array.Empty<AttributeBundleConfig.AttributeBundleConfigItem>();
        return new
        {
            targetConfigured = config.Item != null,
            configuredAttributeCount = Math.Min(attributes.Length, 32),
            configuredAttributesHasMore = attributes.Length > 32,
            attributes = attributes
                .Take(32)
                .Where(attribute => attribute != null)
                .Select(attribute => new
                {
                    group = attribute.Group.ToString(),
                    maxValue = Math.Clamp(attribute.MaxValue, 0, 1000000),
                })
                .ToArray(),
        };
    }

    private static (int Count, bool HasMore) CountBounded<T>(
        System.Collections.Generic.IEnumerable<T> values,
        int limit
    )
    {
        var count = values?.Take(limit + 1).Count() ?? 0;
        return (Math.Min(count, limit), count > limit);
    }

    public void Start()
    {
        Globals.Botbase?.Start();

        Log.AppendFormat(LogLevel.Debug, "[Alchemy] Starting automated alchemy...");
    }

    public void Stop()
    {
        if (Globals.Botbase != null)
            Globals.Botbase.Stop();

        Log.AppendFormat(LogLevel.Debug, "[Alchemy] Stopped automated alchemy");
    }

    public void Register()
    {
        Initialize();

        Log.Debug("[Alchemy] Botbase registered to the kernel!");
    }

    public void Tick()
    {
        if (!Globals.View.IsRefreshing && !AlchemyManager.IsFusing)
            Globals.Botbase.Tick();
    }

    public void Initialize()
    {
        AlchemyEventsSubscriber.Subscribe();
        Globals.Botbase = new Botbase();

        Log.AppendFormat(LogLevel.Notify, "[Alchemy] Initialized botbase");
    }
}
