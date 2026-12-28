using System;
using BepInEx.Logging;
using UnityEngine;

namespace F15EX
{
    /// <summary>One way out for messages: the plugin's BepInEx log. Plugin.Awake sets source before anything else runs.</summary>
    internal static class Log
    {
        internal static ManualLogSource source;
        internal static void Info(string text)=>Write(LogLevel.Info,text);
        internal static void Warn(string text)=>Write(LogLevel.Warning,text);
        internal static void Error(string text)=>Write(LogLevel.Error,text);
        internal static void Error(string text,Exception ex)=>Write(LogLevel.Error,text+": "+ex);
        internal static void Error(Exception ex)=>Write(LogLevel.Error,ex.ToString());
        static void Write(LogLevel level,string text)
        {
            // A message before Awake (offline host, test) must not vanish and must not throw either.
            if(source!=null)source.Log(level,text);
            else if(level==LogLevel.Error)Debug.LogError("[F-15EX] "+text);
            else Debug.Log("[F-15EX] "+text);
        }
    }
}
