# Fader checks

Run `cargo test --release --locked --offline` for tests without audio hardware.

Hardware tests are opt-in and use exact Windows device names. Duplicate names fail
the test instead of selecting a device arbitrarily. Run one test at a time.

- Set `FADER_TEST_INPUT` to a recording device for `capture_timing`. It opens
  the microphone for three seconds without saving or playing the samples.
- Set `FADER_TEST_OUTPUT` to a playback device for `monitor_switching`.
  Both monitoring modes use muted output. This test requires VB-CABLE.
- `cable_roundtrip` sends a quiet tone to VB-CABLE. Close voice calls before running it.

For example, after setting the output name, run
`cargo test --release --locked --offline monitor_switching -- --ignored`.

## Desktop

Debug builds include DesktopChecks.cs. Use
`target\debug\fader.exe --preview target\check.png` with a fresh preview path.
Preview preferences are isolated in a file next to the image. Errors are written
to a file with the .error suffix. Set FADER_ALL=1 to check all translations.
FADER_TEST_CLIP takes a local clip path and optionally uses FADER_TEST_OUTPUT
for a muted loopback check. FADER_IDLE_TEST=1 runs the live mixer for 12 seconds
in soundboard-only mode with no physical microphone. It exits without a screenshot.
Use a new preview path for an empty library. FADER_TEST_NAMING=1 explicitly
enables the normal Windows VB-CABLE rename during a preview.
