#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
mod audio;
mod dsp;
use audio::{Command, Event};
#[cfg(test)]
use std::time::Duration;
use std::{
    io::{BufRead, Write},
    process::{Command as Process, Stdio},
    sync::mpsc::{self, Receiver, Sender},
    thread,
};
struct Session {
    monitor: Option<audio::monitor::Monitor>,
    cmd: Sender<Command>,
    events: Receiver<Event>,
    worker: thread::JoinHandle<()>,
}
impl Session {
    fn start(id: Option<u32>, effect: Option<Box<audio::voice::Voice>>) -> Self {
        let (cmd, rx) = mpsc::channel();
        if effect.is_some() {
            let _ = cmd.send(Command::Voice(effect));
        }
        let (tx, events) = mpsc::channel();
        let worker = thread::spawn(move || {
            if let Err(e) = audio::run(id, rx, &tx) {
                let _ = tx.send(Event::Error(e));
            }
        });
        Self {
            monitor: None,
            cmd,
            events,
            worker,
        }
    }
    fn stop(self) {
        let _ = self.cmd.send(Command::Quit);
        let _ = self.worker.join();
    }
}
#[derive(Default)]
struct App {
    session: Option<Session>,
    quit: bool,
}
impl App {
    fn stop(&mut self) {
        if let Some(s) = self.session.take() {
            s.stop()
        }
    }
    fn api(&mut self, path: &str, body: &[u8]) -> Result<String, String> {
        let data = || std::str::from_utf8(body).map_err(|_| "Invalid data");
        match path {
            "/name" => return audio::naming::apply().map(|()| String::new()),
            "/outputs" => return Ok(audio::monitor::outputs()),
            "/devices" => {
                let (label, microphones) = audio::recording_devices().map_err(|e| e.to_string())?;
                return Ok(format!(
                    "{}\n{}\n{}",
                    audio::cable().is_some() && !label.is_empty(),
                    label.replace(['\r', '\n', '\t'], " "),
                    microphones
                        .into_iter()
                        .map(|(i, n)| format!("{i} {n}"))
                        .collect::<Vec<_>>()
                        .join("\n")
                ));
            }
            "/off" | "/quit" => {
                self.stop();
                self.quit = path == "/quit";
                return Ok(String::new());
            }
            "/start" => {
                let (id, values) = data()?.split_once(':').ok_or("Missing settings")?;
                let settings = dsp::Settings::parse(values).ok_or("Invalid settings")?;
                let (id, effect) = match id.split_once(' ') {
                    Some((id, spec)) => (id, Some(audio::voice::Voice::start(spec)?)),
                    None => (id, None),
                };
                let device = if id == "none" {
                    None
                } else {
                    Some(id.parse().map_err(|_| "Invalid mic")?)
                };
                self.stop();
                let session = Session::start(device, effect);
                let _ = session.cmd.send(Command::Settings(Box::new(settings)));
                self.session = Some(session);
                return Ok(String::new());
            }
            _ => (),
        }
        let s = self.session.as_mut().ok_or("Mixer is offline")?;
        let level = |text: &str| {
            text.parse::<i32>()
                .map(|v| v.clamp(-600, 0))
                .map_err(|_| "Invalid volume")
        };
        let command = match path {
            "/monitor" => {
                s.monitor = None;
                if data()? == "off" {
                    let _ = s.cmd.send(Command::Tap(None));
                } else {
                    let mut args = data()?.splitn(3, ' ');
                    let cable = match args.next() {
                        Some("direct") => false,
                        Some("cable") => true,
                        _ => return Err("Invalid monitor mode".into()),
                    };
                    let db = level(args.next().ok_or("Missing monitor volume")?)?;
                    let id = args.next().ok_or("Choose headphones")?;
                    s.monitor = Some(audio::monitor::Monitor::start(
                        &s.cmd,
                        id.to_string(),
                        cable,
                        db,
                    )?);
                }
                return Ok(String::new());
            }
            "/volume" => {
                if let Some(m) = &s.monitor {
                    m.volume(level(data()?)?)
                }
                return Ok(String::new());
            }
            "/voice" => Command::Voice(match data()? {
                "off" => None,
                spec => Some(audio::voice::Voice::start(spec)?),
            }),
            "/meter" => {
                let mut levels = [0f64; 3];
                let mut ended = String::new();
                let mut warning = String::new();
                let mut positions = String::new();
                for event in s.events.try_iter() {
                    match event {
                        Event::Peaks(p) => {
                            for i in 0..3 {
                                levels[i] = levels[i].max(p[i])
                            }
                        }
                        Event::Voice(state) => positions.push_str(&format!("\nvoice {state}")),
                        Event::ClipError(e) => warning = e,
                        Event::Position(id, time, len) => {
                            positions.push_str(&format!("\n@{id},{time},{len}"))
                        }
                        Event::Ended(id) => ended.push_str(&format!(" {id}")),
                        Event::Error(e) => return Err(e),
                    }
                }
                if s.worker.is_finished() {
                    return Err("Audio stream stopped".into());
                }
                let mut reply = format!("{} {} {}{ended}", levels[0], levels[1], levels[2]);
                if let Some(error) = s.monitor.as_mut().and_then(|m| m.failure()) {
                    s.monitor = None;
                    reply.push('\n');
                    reply.push_str(&error);
                }
                if !warning.is_empty() {
                    reply.push_str(&format!("\nclip {warning}"));
                }
                reply.push_str(&positions);
                return Ok(reply);
            }
            "/settings" => Command::Settings(Box::new(
                dsp::Settings::parse(data()?).ok_or("Invalid settings")?,
            )),
            "/loop" => {
                let (id, on) = data()?.split_once(' ').ok_or("Invalid pad")?;
                Command::Repeat(id.parse().map_err(|_| "Invalid pad")?, on == "1")
            }
            "/stop" => Command::Stop(data()?.parse().map_err(|_| "Invalid pad")?),
            _ => {
                let id = path
                    .strip_prefix("/play/")
                    .and_then(|x| x.parse::<u32>().ok())
                    .ok_or("Unknown command")?;
                let (repeat, file) = data()?.split_once(' ').ok_or("Missing sound")?;
                let (position, file) = file.split_once(' ').ok_or("Missing playback position")?;
                let ms = position
                    .parse::<u64>()
                    .map_err(|_| "Invalid playback position")?;
                let path = std::path::PathBuf::from(file);
                if id == 0 || !path.is_absolute() || !path.is_file() {
                    return Err("Local sound file missing".into());
                }
                Command::Play(id, audio::file::open(path, ms), repeat == "1")
            }
        };
        s.cmd.send(command).map_err(|_| "Audio unavailable")?;
        Ok(String::new())
    }
}
// Only the bundled desktop window has these anonymous pipes. No network listener.
fn main() -> std::io::Result<()> {
    let exe = std::env::current_exe()?
        .with_file_name("Runtime")
        .join("Fader.Desktop.exe");
    let mut cmd = Process::new(exe);
    if cfg!(debug_assertions) {
        cmd.args(std::env::args_os().skip(1));
    }
    let mut child = cmd.stdin(Stdio::piped()).stdout(Stdio::piped()).spawn()?;
    let mut input = child.stdin.take().unwrap();
    let output = std::io::BufReader::new(child.stdout.take().unwrap());
    let mut app = App::default();
    for line in output.lines() {
        let Ok(line) = line else { break };
        let (path, body) = line.split_once('\t').unwrap_or((&line, ""));
        let (code, value) = match app.api(path, body.as_bytes()) {
            Ok(text) => ("ok", text),
            Err(text) => ("error", text),
        };
        if writeln!(
            input,
            "{}\t{}",
            code,
            value.replace('\r', "").replace('\n', "\t")
        )
        .is_err()
            || app.quit
        {
            break;
        }
    }
    app.stop();
    drop(input);
    child.wait()?;
    Ok(())
}
#[cfg(test)]
mod monitor_tests {
    use super::*;

    #[test]
    #[ignore = "Requires VB-CABLE and FADER_TEST_OUTPUT. Monitoring is muted."]
    fn monitor_switching() {
        let mut app = App::default();
        let devices = app.api("/outputs", b"").unwrap();
        let target =
            std::env::var("FADER_TEST_OUTPUT").expect("Set FADER_TEST_OUTPUT to an output name");
        let mut matches = devices
            .lines()
            .filter_map(|line| line.split_once(' '))
            .filter(|(_, name)| *name == target);
        let (id, _) = matches.next().expect("No matching monitor output");
        assert!(matches.next().is_none(), "Ambiguous monitor output");
        let start = format!("none:{}", ["0"; 40].join(","));
        app.api("/start", start.as_bytes()).unwrap();
        for mode in ["direct", "cable"] {
            app.api("/monitor", format!("{mode} -600 {id}").as_bytes())
                .unwrap();
            app.api("/volume", b"-600").unwrap();
            thread::sleep(Duration::from_millis(700));
            let meter = app.api("/meter", b"").unwrap();
            assert!(!meter.contains('\n'), "{meter}");
            app.api("/monitor", b"off").unwrap();
            assert!(app.session.as_ref().unwrap().monitor.is_none());
        }
        app.api("/monitor", b"direct -600 invalid-device").unwrap();
        thread::sleep(Duration::from_millis(350));
        assert!(
            app.api("/meter", b"")
                .unwrap()
                .contains("Select an available headphone output")
        );
        assert!(!app.api("/meter", b"").unwrap().contains('\n'));
        app.stop();
    }
}
