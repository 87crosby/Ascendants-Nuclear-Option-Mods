using System;
using System.Reflection;
using UnityEngine;

/// <summary>Jet sounds of game 0.35: a turbine has a spool and an intake source and separate clips inside and outside, a reheat
/// stage has a near and a distant source, and the nozzle has no source of its own any more.</summary>
internal static class EngineSound035
{
    static FieldInfo F(object o, string name) =>
        o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ?? throw new MissingFieldException(o.GetType().Name, name);
    static T Get<T>(object o, string name) => (T)F(o, name).GetValue(o);
    static void Set(object o, string name, object value) => F(o, name).SetValue(o, value);

    internal static float Level(Turbojet jet) => Get<float>(jet, "turbineAudioVolume");

    /// <summary>Gives an added engine its own copy of the donor's turbine sounds, and any engine its volume.</summary>
    internal static void Turbine(Turbojet jet, Turbojet donor, float level)
    {
        if (jet != donor)
        {
            foreach (var name in new[] { "turbineSpoolAudio", "turbineIntakeAudio" }) Set(jet, name, Copy(Get<AudioSource>(donor, name), jet.gameObject));
            foreach (var name in new[] { "interiorSpoolSound", "exteriorSpoolSound", "turbineAudioBasePitch", "turbineAudioPitchRange" }) Set(jet, name, Get<object>(donor, name));
        }
        Set(jet, "turbineAudioVolume", level);
    }

    /// <summary>The sounds of a reheat stage made from a template. The one that keeps the template's own outlet passes owner null.</summary>
    internal static void Reheat(object stage, object template, GameObject owner)
    {
        foreach (var name in new[] { "source", "distantSource" })
        {
            var basis = Get<AudioSource>(template, name);
            if (!basis) throw new InvalidOperationException("Missing native reheat sound " + name);
            Set(stage, name, owner ? Copy(basis, owner) : basis);
        }
        foreach (var name in new[] { "interiorSound", "exteriorSound", "afterburnerVolume" }) Set(stage, name, Get<object>(template, name));
    }

    internal static AudioSource Copy(AudioSource basis, GameObject owner)
    {
        var s = owner.AddComponent<AudioSource>();
        s.clip = basis.clip; s.outputAudioMixerGroup = basis.outputAudioMixerGroup;
        s.loop = basis.loop; s.playOnAwake = basis.playOnAwake;
        s.spatialBlend = basis.spatialBlend; s.spread = basis.spread; s.dopplerLevel = basis.dopplerLevel;
        s.minDistance = basis.minDistance; s.maxDistance = basis.maxDistance; s.rolloffMode = basis.rolloffMode;
        if (s.rolloffMode == AudioRolloffMode.Custom)
            s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, basis.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
        s.pitch = basis.pitch; s.volume = 0f;
        return s;
    }
}
