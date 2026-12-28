// HC77AircraftController, lane runtime-B2 part (R4; R3 seam S1 hook AddLaneB2Features, controller :129 / :223).
// Lane B2 adds no per-step feature: the AI states run as native PilotBaseStates (HC77RoleRouter, HC77TransportState,
// HC77PalletStrikeState), the cockpit apps are driven by the native HUD / MFD managers (HC77UiInstaller) and telemetry is a static
// read API (HC77Telemetry). The hook only exposes the read-only AI view for telemetry and the apps.
using System.Collections.Generic;

namespace HC77Runtime
{
    public sealed partial class HC77AircraftController
    {
        /// <summary>0.3.8: AI-only heavy-jet flight stability, CFIT protection, and landing assist.</summary>
        public HC77AiFlightGuard AiFlight { get; private set; }

        partial void AddLaneB2Features(List<HC77Feature> features)
        {
            AiFlight = new HC77AiFlightGuard(this);
            features.Add(AiFlight);
        }

        /// <summary>The HC-77 AI state currently flying this aircraft ("Transport", "PalletStrike") or null (native / player).</summary>
        public string AIStateName
        {
            get
            {
                var agent = HC77AI.GetAgent(this);
                var s = agent?.Pilot?.currentState;
                if (s == null || !agent.OwnsState(s)) return null;
                return s is HC77PalletStrikeState ? "PalletStrike" : "Transport";
            }
        }

        /// <summary>The router's last decision reason for this aircraft (null before the first routing).</summary>
        public string AIRouteReason => HC77RoleRouter.LastReason.TryGetValue(this, out var r) ? r : null;
    }
}
