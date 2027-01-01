using System;
using System.Collections.Generic;

namespace B58
{
    /// <summary>
    /// The steps of the registration. For the player the first fault ends it: Plugin.Register takes everything back and the game runs without the aircraft.
    /// In the private test copy (environment variable B58_TRIAL_STAGES=1) a failed step is written down and the next one is tried,
    /// so that one start of the game shows all faults and not only the first.
    /// </summary>
    internal static class Stage
    {
        internal static readonly bool KeepGoing=Environment.GetEnvironmentVariable("B58_TRIAL_STAGES")=="1";
        internal static readonly List<string> Faults=new List<string>();
        internal static void Run(string name,Action step)
        {
            if(!KeepGoing){step();return;}
            try{step();}
            catch(Exception ex)
            {
                Faults.Add(name);
                Log.Error("stage "+name+" failed",ex);
            }
        }
    }
}
