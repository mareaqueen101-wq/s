using System;
using System.Collections.Generic;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Plugins;
using RSBot.Statistics.Stats;

namespace RSBot.Statistics
{
    public class StatisticsPlugin : IPlugin
    {
        public string InternalName => "RSBot.Statistics";

        public void Initialize()
        {
            CalculatorRegistry.Initialize();

            // Register the instance-side statistics provider backing the live-data payload
            // so the Configure Character dialog can show this session's values.
            IpcCommandProviders.Statistics = CaptureStatistics;
        }

        public void OnLoadCharacter() { }

        private static List<IpcStatisticInfo> CaptureStatistics()
        {
            var result = new List<IpcStatisticInfo>();
            foreach (var calculator in CalculatorRegistry.Calculators)
            {
                try
                {
                    result.Add(
                        new IpcStatisticInfo { Name = calculator.Name, Value = Convert.ToDouble(calculator.GetValue()) }
                    );
                }
                catch
                {
                    // A single failing calculator must not break the whole snapshot.
                }
            }

            return result;
        }
    }
}
