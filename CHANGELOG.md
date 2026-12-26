# Changelog

[Project guide](README.md) · [Detailed Chinese notes](CodexTools/README.md)

Version headings refer to source revisions. The entries below summarize the project notes and do not imply that packaged releases or in-game tests are available.

## Unreleased

- Added [localize.py](localize.py) to switch 131 static labels in the scene picker and director workspace between English, Japanese and Simplified Chinese. Run it without a game path to check the translations without writing files. Runtime messages and game content retain their existing language.
- Added an English build guide, multilingual first-shot instructions and this changelog.

## 0.8.12

- Open the workspace on Actors. Switch between environment, actors, paths, shots and recording from the top bar. Standalone battle scenes also expose troop deployment.
- Select objects on the left and edit them on the right. Save and load under Project, or hide side panels under Layout.
- Draw an actor path on the ground. Press Enter to finish, Backspace or Ctrl+Z to undo the last point, and Esc to cancel.
- Select newly created shots automatically. Both immediate and triggered recording apply the current shot settings.

## 0.8.11

- Replaced the second rendering view and per-frame PNG export with Windows Graphics Capture. Record one selected shot from the game window, even when a project has several saved cameras.
- Hide the director panels and mission HUD during capture. F9 or Esc stops recording and restores the editing view. Recording preserves the user's pause state.
- Encode silent H.264 MP4 with BT.709 limited-range color. Capture reports distinguish sampled, repeated and skipped frames.

## 0.8.10

- Reduced dialog borders and fixed clipping in the scene list. Added per-camera diagnostic logs to the previous PNG capture workflow.

## 0.8.9

- Improved panel backgrounds and input contrast. Centered dialogs and aligned buttons and search results.

## 0.8.8

- Fixed a resource-loading failure in scene selection and the workspace. Added checks for requested UI resource groups and better initialization diagnostics.

## 0.8.5

- Remember the video directory, offer wall levels for supported scenes and show framing guides based on field of view and output aspect ratio. Refined action names while retaining the original IDs.
