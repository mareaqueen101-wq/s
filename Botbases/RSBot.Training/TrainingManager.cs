using System;
using System.Timers;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Training.Bundle;

namespace RSBot.Training
{
    public class TrainingManager
    {
        private readonly Timer _pickPetTimer = new(200);

        public TrainingManager()
        {
            _pickPetTimer.Elapsed += OnPickPetTimerElapsed;
            _pickPetTimer.AutoReset = true;
            _pickPetTimer.Start();
        }

        public static void ApplyTrainingArea(float x, float y, ushort region)
        {
            Position pos = new(x, y, region);

            var currentArea = PlayerConfig.Profile.Training.Areas.Find(a => a.IsActive);

            if (currentArea == null)
            {
                currentArea = new TrainingAreaConfig
                {
                    Name = "Custom Area",
                    Region = pos.Region.Id,
                    X = pos.XOffset,
                    Y = pos.YOffset,
                    Z = pos.ZOffset,
                    IsActive = true,
                };

                PlayerConfig.Profile.Training.Areas.Add(currentArea);
            }

            currentArea.Region = pos.Region.Id;
            currentArea.X = pos.XOffset;
            currentArea.Y = pos.YOffset;
            currentArea.Z = pos.ZOffset;
            currentArea.IsActive = true;

            Log.Notify(
                "[Training area] New training area coordinates set. "
                    + $"X: {pos.XOffset}, Y: {pos.YOffset}, Z: {pos.ZOffset}, Region: {pos.Region}"
            );
            EventManager.FireEvent("OnSetTrainingArea");
        }

        /// <summary>
        ///     Decides whether the pet pickup timer may run. Runs only while the bot is stopped (PERF-03).
        ///     Seam: not yet used by the timer.
        /// </summary>
        public static bool ShouldPickUpWithPet(
            bool botRunning,
            bool gameReady,
            bool lootConfigured,
            bool useAbilityPet,
            bool loopConfigured,
            bool playerPresent,
            bool hasActiveAbilityPet,
            bool pickupRunning
        )
        {
            return !botRunning
                && gameReady
                && lootConfigured
                && loopConfigured
                && playerPresent
                && useAbilityPet
                && hasActiveAbilityPet
                && !pickupRunning;
        }

        private void OnPickPetTimerElapsed(object sender, ElapsedEventArgs e)
        {
            try
            {
                var lootConfigured = Bundles.Loot.Config != null;
                var pickUp = ShouldPickUpWithPet(
                    botRunning: Kernel.Bot.Running,
                    gameReady: Game.Ready,
                    lootConfigured: lootConfigured,
                    useAbilityPet: lootConfigured && Bundles.Loot.Config.UseAbilityPet,
                    loopConfigured: Bundles.Loop.Config != null,
                    playerPresent: Game.Player != null,
                    hasActiveAbilityPet: Game.Player?.HasActiveAbilityPet == true,
                    pickupRunning: PickupManager.RunningAbilityPetPickup
                );

                if (pickUp)
                    PickupManager.RunAbilityPet(Game.Player.Position);
            }
            catch (Exception ex)
            {
                //A timer callback that throws can take the process down. Log once per distinct error (PERF-03).
                Log.FatalOnce(ex);
            }
        }
    }
}
