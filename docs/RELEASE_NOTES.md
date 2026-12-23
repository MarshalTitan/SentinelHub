# Sentinel Hub 0.19.3.1

- Open **Automatic Theming → Review matches** to approve or revoke an individual window match. Dashboard cards now request updates only while visible. Local backup failures preserve the previous copy and display a separate message.
- **Appearance** now has pages for Prism, automatic theming, coverage reports, tracker settings and character backups. Choose a page from the selector at the top.
- **/shub prism** manages native appearance, login behaviour, HUD categories, icons and rendering preferences. Prism still checks compatibility before applying changes.
- **/shub automatic** controls recognition, rules, approvals and window exclusions. **/shub coverage** starts and stops scans, tracks progress and exports local reports. Detection counts do not establish visual quality.
- **/shub tracker** controls the compact Sentinel HUD tracker and the larger Pinned Goals window independently. Sharing pinned progress or custom names requires a separate choice for each character.
- **/shub looks** backs up each settings group locally and attaches settings to a Sentinel Profiles profile. Applying a profile still requires review. Native write approval and sharing permissions stay outside these backups.
- Add dashboard cards or Quick Launch buttons, search by name, or favourite a page in Appearance. The Health page includes Prism conflicts when available.

Update the corresponding optional plugins for the new controls. Older versions can still use the previous appearance controls. In-game positioning and rendering require a live client check.
