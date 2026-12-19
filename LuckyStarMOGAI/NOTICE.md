LuckyStarMOGAI is derived from NiGuangOwO/LuckyStar, commit 51c2a355a44200eb59c374c8211001c80f4b9d30.
Original project: https://github.com/NiGuangOwO/LuckyStar
Original author: NiGuangOwO. Original license: AGPL-3.0-or-later.
Modified by Laficia on 2026-11-13: independent identity/version; CN farm profiles; Ruby Sea three-cave patrol, normal loading transitions, per-session observation counts, and lifecycle/stop handling.
ECommons 3.2.0.15: https://github.com/NightmareXIV/ECommons (MIT); see THIRD-PARTY-LICENSES/ECommons-MIT.txt.
The B-rank route data in src/Data/BRankRoutes.json is derived from img02/HuntHelper, commit 0c07d87a1e951f9dce7a17e500d41bbc752bee94 (MIT). It includes distinct B-flagged map coordinates and B-rank name IDs cross-checked against the Chinese game client. See THIRD-PARTY-LICENSES/HuntHelper-MIT.txt.
Source, tests and build instructions accompany this release. No warranty; see LICENSE.md.
2026-11-14: added optional RSR, Wrath lease, and Prome public IPC adapters, selected-target approach and owned-switch lifecycle. No third-party rotation implementation is included.
2026-11-14: added mounted flight between targets and within caves, mounted underwater travel, per-kind observed kill goals, shared cave progress, completed-kind filtering, and in-game completion notifications.
2026-11-14: fixed dismount animation descent falsely invalidating a completed landing and added a bounded native dismount handoff when flight ends just above verified ground; combat approach now respects job attack distance and target hitbox to avoid chasing within range.
2026-11-14: restored the original compact farm rows and header, inserted the Ruby Sea row below Rak'tika, and placed the rotation-provider dropdown beside the first-target delay option. Existing farm behavior and saved selections are retained.

2026-11-15: restored the upstream controller for the original six projects. Original movement/refresh methods are preserved; only rotation start/stop and target-ready callbacks adapt other engines. New cave routing and quotas are Ruby Sea only.
2026-11-15: added the user-requested S-spawn stop guard for the seven existing farm targets. It validates the current-world/territory/map/instance identity against live local objects or displayed Sonar announcements. No Sonar implementation or private assembly is included, and vnavmesh is unchanged.
2026-11-19: added automatic death recovery (confirm return prompt, teleport back to the original farm zone via unlocked aetheryte, preserve Ruby Sea session counts, keep S-spawn watch active, verify world/instance).
2026-12-06: added the B-rank hunting tab and patrol loop across 47 zones (77 marks, 920 unique waypoints derived from img02/HuntHelper MIT data) with per-mark kill goals, flight interruption on sighting, and automatic stop notification on completion.
2026-12-12: added bounded navigation recovery and combat positioning checks, improved B-rank patrol ordering and kill confirmation, and revised the window layout and regression tests.
2026-12-13: kept navigation recovery active during the final descent on original preset routes and added a timeout for dismount confirmation.
2026-12-20: added automatic navigation routing (preferring Navex public IPC when loaded and falling back to vnavmesh automatically without manual switching), cached IPC gateways, fixed legacy flight/stop hardcoding and scan/probe/config issues, extended slash commands, and redesigned the ImGui window layout and theme. No Navex assembly is included.
