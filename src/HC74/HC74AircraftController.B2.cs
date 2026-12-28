// HC74AircraftController, lane runtime-B2 part (R4; R3 seam S1 hook AddLaneB2Features, controller :129 / :223).
// Lane B2 adds no per-step feature: the AI states run as native PilotBaseStates (HC74RoleRouter, HC74TransportState,
// HC74PalletStrikeState), the cockpit apps are driven by the native HUD / MFD managers (HC74UiInstaller) and telemetry is a static
// read API (HC74Telemetry). The hook only exposes the read-only AI view for telemetry and the apps.
using System.Collections.Generic;

namespace HC74Runtime
{
    public sealed partial class HC74AircraftController
    {
        partial void AddLaneB2Features(List<HC74Feature> features)
        {
            // no stepped B2 feature (see the header); the AI module binds its [AI] switches in HC74AI.EnsureInitialized.
        }

        /// <summary>The HC-74 AI state currently flying this aircraft ("Transport", "PalletStrike") or null (native / player).</summary>
        public string AIStateName
        {
            get
            {
                var agent = HC74AI.GetAgent(this);
                var s = agent?.Pilot?.currentState;
                if (s == null || !agent.OwnsState(s)) return null;
                return s is HC74PalletStrikeState ? "PalletStrike" : "Transport";
            }
        }

        /// <summary>The router's last decision reason for this aircraft (null before the first routing).</summary>
        public string AIRouteReason => HC74RoleRouter.LastReason.TryGetValue(this, out var r) ? r : null;
    }
}
