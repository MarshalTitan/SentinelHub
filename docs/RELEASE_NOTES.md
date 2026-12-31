# Sentinel Hub 0.24.0.1

- Show movement overrides only for supported decisions. Guidance and preview plugins identify where to configure travel. Existing preferences are preserved.
- Compare observed route duration, retry counts and failure categories. Only matched departures and confirmed arrivals qualify for timing.
- Open **Navigation → Movement Optimization** or `/shub movement` to set character defaults and optional per-plugin movement settings. Existing travel restrictions and route-specific safeguards remain in force.
- Use `/shub speed` for measured movement speed, route ownership and the optional floating monitor. Position sampling continues with Hub closed, including manual movement. The monitor starts hidden.
- Use `/shub mileage` to compare moving, stationary and restricted time for the current session and prior days. Add the Movement dashboard preset or pin individual cards for travel and Prism diagnostics.
- Save a character or selected profile copy in Navigation → Backups and Profiles. Restore through the travel preference draft.
- Requires compatible providers for automation and current Prism for UI diagnostics. Analytics exclude known discontinuities and label unreported movement as manual. The route summaries cannot establish who pressed a specific action. Live gameplay verification is pending.
