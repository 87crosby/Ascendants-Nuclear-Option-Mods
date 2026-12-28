using UnityEngine;

namespace AN225
{
    /// <summary>
    /// Flood lamps under the ceiling of the flight deck and over the loadmaster's desk. The deck has a closed roof, so with the sun behind the
    /// aircraft the panels are nearly black. The lamps give a fixed share of the sun of the moment: they lift the shade by day and fade out by
    /// themselves in the evening, when the lit lettering takes over. Only for the player's own aircraft while a camera is inside.
    /// </summary>
    public sealed class DeckLight : MonoBehaviour
    {
        // Metres right, station aft of the nose tip, height: place of the lamp and the point it looks at.
        static readonly (Vector3 at, Vector3 to)[] Places =
        {
            (new Vector3(0f, 8.60f, 4.22f), new Vector3(0f, 6.20f, 2.95f)),
            (new Vector3(-.95f, 10.55f, 4.15f), new Vector3(-.95f, 11.95f, 2.95f)),
        };
        // Part of the sunlight at 1 m. The panel is 2.7 m away, so about a tenth of the sun arrives there.
        const float Share = 1.1f, ShareDesk = .45f, Range = 4.6f, Cone = 128f, Core = 70f;
        public Light[] lamps;
        public UnitPart owner;
        Displays glass;
        float look;

        internal static void Install(Aircraft a)
        {
            var d = a.gameObject.AddComponent<DeckLight>();
            d.owner = Rigging.Part("cockpit");
            d.lamps = new Light[Places.Length];
            for (int i = 0; i < Places.Length; i++)
            {
                Vector3 at = Flight.Point(Places[i].at.x, Places[i].at.y, Places[i].at.z), to = Flight.Point(Places[i].to.x, Places[i].to.y, Places[i].to.z);
                var lamp = new GameObject("AN225_DeckLamp" + i) { layer = d.owner.gameObject.layer }.AddComponent<Light>();
                lamp.transform.SetParent(d.owner.transform, false);
                lamp.transform.SetPositionAndRotation(a.transform.TransformPoint(at), a.transform.rotation * Quaternion.LookRotation(to - at));
                lamp.type = LightType.Spot;
                lamp.spotAngle = Cone;
                lamp.innerSpotAngle = Core;
                lamp.range = Range;
                lamp.color = new Color(1f, .96f, .90f);
                lamp.shadows = LightShadows.None;
                lamp.enabled = false;
                d.lamps[i] = lamp;
            }
        }

        void Awake() => glass = GetComponent<Displays>();

        void Update()
        {
            if (Time.unscaledTime < look) return;
            look = Time.unscaledTime + .2f;
            var sky = NetworkSceneSingleton<LevelInfo>.i;
            float sun = sky && sky.sun && sky.sun.isActiveAndEnabled ? sky.sun.intensity : 0f;
            bool power = glass && sun > .01f && owner && !owner.IsDetached() && owner.hitPoints > 0f;
            for (int i = 0; i < lamps.Length; i++)
            {
                if (!lamps[i]) continue;
                bool lit = power && (i == 0 ? glass.Seated : glass.AtHold);
                if (lit) lamps[i].intensity = sun * (i == 0 ? Share : ShareDesk);
                if (lamps[i].enabled != lit) lamps[i].enabled = lit;
            }
        }
    }
}
