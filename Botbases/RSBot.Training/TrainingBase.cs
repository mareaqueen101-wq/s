using System;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.Core.Plugins;
using RSBot.Training.Bot;
using RSBot.Training.Bundle;
using RSBot.Training.Components;
using RSBot.Training.Subscriber;

namespace RSBot.Training
{
    public class TrainingBase : IBotbase
    {
        public TrainingManager Manager { get; private set; }
        public string Name => "RSBot.Training";
        public Area Area => ResolveArea(Container.Bot);

        /// <summary>
        ///     Returns the training area of the given bot.
        /// </summary>
        internal static Area ResolveArea(Botbase bot)
        {
            return bot != null ? bot.Area : default(Area);
        }

        /// <summary>
        ///     Ticks this instance. It's the botbase main-loop
        /// </summary>
        public void Tick()
        {
            // Container.Bot is created by Register(). Before that, there is nothing to tick.
            if (Container.Bot == null)
                return;

            if (!Kernel.Bot.Running)
                return;

            if (Game.Player.Exchanging)
                return;

            if (Game.Player.Untouchable)
                return;

            if (Game.Player.State.LifeState == LifeState.Dead)
                return;

            // Drive dynamic scriptless navigation to the training area one short step per tick.
            if (!PlayerConfig.Profile.Training.AssistantModeEnabled)
            {
                if (Container.Bot.Navigator.IsActive)
                {
                    if (Container.Bot.Area.Position.DistanceToPlayer() <= Container.Bot.Area.Radius)
                    {
                        Container.Bot.Navigator.Clear();
                    }
                    else
                    {
                        var stepResult = Container.Bot.Navigator.Tick();
                        if (stepResult != NavigationStepResult.Reached)
                            return;
                    }
                }
                else if (Container.Bot.Area.Position.DistanceToPlayer() > Container.Bot.Area.Radius + 50)
                {
                    Bundles.Loop.Start();

                    if (Container.Bot.Navigator.IsActive)
                    {
                        Container.Bot.Navigator.Tick();
                        return;
                    }
                }

                if (Bundles.Loop.Running)
                    return;
            }

            //Nothing if in scroll state!
            if (
                Game.Player.State.ScrollState == ScrollState.NormalScroll
                || Game.Player.State.ScrollState == ScrollState.ThiefScroll
            )
                return;

            try
            {
                Container.Bot.Tick();
            }
            catch (Exception ex)
            {
                Log.Fatal(ex);
            }
        }

        /// <summary>
        ///     Starts this instance.
        /// </summary>
        public void Start()
        {
            if (PlayerConfig.Profile.Training.AssistantModeEnabled)
                return;

            if (Kernel.Bot.Botbase.Area.Position.X == 0)
            {
                Log.WarnLang("ConfigureTrainingAreaBeforeStartBot");
                Kernel.Bot.Stop();
            }

            //Already reloading when config saved via ConfigSubscriber
            //Bundles.Reload();
            //Container.Bot.Reload();
        }

        /// <summary>
        ///     Stops this instance.
        /// </summary>
        public void Stop()
        {
            lock (Container.Lock)
            {
                Container.Bot?.Navigator?.Clear();
                Container.Bot?.Assistant?.Stop();
                Container.Bot?.ClearVehicleSettle();
                Bundles.Stop();
            }
        }

        /// <summary>
        ///     Always initialize the botbase so other botbases can make use of its otherwise internal features.
        /// </summary>
        public void Register()
        {
            Manager = new TrainingManager();
            Container.Lock = new object();
            Container.Bot = new Botbase();

            //Bundles.Reload();

            BundleSubscriber.SubscribeEvents();
            ConfigSubscriber.SubscribeEvents();
            TeleportSubscriber.SubscribeEvents();

            ScriptManager.CommandHandlers.Add(new TrainingAreaScriptCommand());
            Log.Debug("[Training] Botbase registered to the kernel!");
        }
    }
}
