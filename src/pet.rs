use super::{App, Duration, Instant, TimerMode, flag, with};
use slint::{Image, Rgba8Pixel, SharedPixelBuffer};

// Original 18 × 16 pixel art from DashboardPet.cs. Build a small strip once
// per selected pet: rest, blink, three poses and their reflected counterparts.
const PETS: [[&[u8; 18]; 16]; 3] = [
    [
        b"....##......##....",
        b"....#W#....#W#....",
        b"....#PP####PP#....",
        b"...#WWWWWWWWWW#...",
        b"...#WWWWWWWWWW#...",
        b"..#WWWEEWWEEWWW#..",
        b"..#WPPEEWWEEPPW#..",
        b"..#WWWWWPPWWWWW#..",
        b"...#SWWWWWWWWC#...",
        b".##.##SSSSSS##....",
        b"#WW#.#WWYYWW#.....",
        b"#WS##WWWWWWWS#....",
        b".#WW#WWWWWWWS#....",
        b"..#SS#WWSSWW#.....",
        b"...###WW##WW#.....",
        b"......##..##......",
    ],
    [
        b"....##......##....",
        b"...#OO#....#OO#...",
        b"...#POO####OOP#...",
        b"...#OOOOOOOOOO#...",
        b"..#OOWWOOOOWWOO#..",
        b"..#OOOOOOOOOOOO#..",
        b"..#OOEEOOOOEEOO#..",
        b"..#WOEEOWWOEEOW#..",
        b"..#WWWW####WWWW#..",
        b"...#WWWWPPWWWW#...",
        b".##.##RRRRRR##....",
        b"#WO##OOWYYWOO#....",
        b"#OOO#OOWWWWOO#....",
        b".###D#OOWWOO#.....",
        b"....##WW##WW#.....",
        b"......##..##......",
    ],
    [
        b"..................",
        b"....###....###....",
        b"...#GGG#..#GGG#...",
        b"..#GWWWG##GWWWG#..",
        b"..#GWEEWGGWEEWG#..",
        b"..#GWEEWGGWEEWG#..",
        b".#GGGGGGGGGGGGGG#.",
        b".#GPPG#GGGG#GPPG#.",
        b".#GGGGG####GGGGG#.",
        b"..#AGGGGGGGGGGA#..",
        b"...##AGGGGGGA##...",
        b"..#GG#GLLLLG#GG#..",
        b".#GGA#LLLLLL#AGG#.",
        b".#AAA#GLLLLG#AAA#.",
        b"..##GG######GG##..",
        b"....##......##....",
    ],
];

pub fn sprites(kind: i32) -> Image {
    let Some(rows) = PETS.get((kind - 1) as usize) else {
        return Image::default();
    };
    let mut strip = SharedPixelBuffer::<Rgba8Pixel>::new(18 * 8, 16);
    let pixels = strip.make_mut_slice();
    for frame in 0..8 {
        let pose = if frame >= 5 { frame - 3 } else { frame };
        for (y, row) in rows.iter().enumerate() {
            for (x, &pixel) in row.iter().enumerate() {
                let rgb: u32 = match pixel {
                    b'E' if pose == 1 && rows[y + 1][x] == b'E' => {
                        if kind == 2 {
                            0xf69b49
                        } else {
                            0xfffdf7
                        }
                    }
                    b'#' | b'E' => 0x242439,
                    b'W' => 0xfffdf7,
                    b'P' => 0xff9caa,
                    b'S' => 0xc1cbe1,
                    b'C' => 0xe5ebff,
                    b'Y' => 0xffcf54,
                    b'O' => 0xf69b49,
                    b'R' => 0xe14d59,
                    b'D' => 0xab582d,
                    b'G' => 0x8eda73,
                    b'A' => 0x479f62,
                    b'L' => 0xe7f8a8,
                    _ => continue,
                };
                let (mut px, mut py) = (x as i32, y);
                if pose >= 2 && y >= 13 {
                    let left = x < 9;
                    if pose == 4 || left == (pose == 2) {
                        py -= 1;
                    }
                    px += if left == (pose == 3) { 1 } else { -1 };
                }
                if pose == 3 && kind != 3 && x < 4 && y >= 9 {
                    py -= 1;
                }
                if !(0..18).contains(&px) {
                    continue;
                }
                if frame >= 5 {
                    px = 17 - px;
                }
                let [_, r, g, b] = rgb.to_be_bytes();
                pixels[py * 144 + frame * 18 + px as usize] = Rgba8Pixel::new(r, g, b, 255);
            }
        }
    }
    Image::from_rgba8(strip)
}

#[derive(Clone, Copy, PartialEq)]
pub enum Motion {
    Blink,
    Run,
    Hop,
    Eat,
}

impl App {
    pub(super) fn rest_pet(&self) {
        self.pet_timer.stop();
        self.i.set_pet_frame(0);
        self.i.set_pet_travel(0.);
        self.i.set_pet_lift(0.);
    }

    // Use the existing one-second heartbeat to schedule occasional activity.
    // Only animated poses need the short-lived timer.
    pub(super) fn pet_tick(&self) {
        if self.pet_timer.running() || self.motion.running() || !self.i.get_notice().is_empty() {
            return;
        }
        if self.secs % 32 == 7 {
            self.play_pet(if self.i.get_opened() || self.i.get_timing() {
                Motion::Hop
            } else {
                Motion::Run
            });
        } else if self.secs % 5 == 3 {
            self.play_pet(Motion::Blink);
        }
    }

    pub(super) fn play_pet(&self, motion: Motion) {
        if self.i.get_pet() == 0
            || !flag(&self.c, "PetMotion", true)
            || !flag(&self.c, "NotchEnabled", true)
            || (!self.i.get_opened() && self.i.get_body_h() < 32.)
        {
            return;
        }
        self.rest_pet();
        if motion == Motion::Blink {
            self.i.set_pet_frame(1);
            self.pet_timer
                .start(TimerMode::SingleShot, Duration::from_millis(165), || {
                    with(|a| a.rest_pet())
                });
            return;
        }
        let start = Instant::now();
        let opened = self.i.get_opened();
        self.pet_timer
            .start(TimerMode::Repeated, Duration::from_millis(80), move || {
                with(|a| {
                    let i = &a.i;
                    let step = (start.elapsed().as_millis() / 80) as i32;
                    let run = motion == Motion::Run;
                    let steps = if run { 24 } else { 12 };
                    if step >= steps
                        || opened != i.get_opened()
                        || (!opened
                            && (i.get_body_h() < 32.
                                || i.get_timing() && run
                                || !i.get_notice().is_empty()))
                    {
                        a.rest_pet();
                        return;
                    }
                    let phase = step as f32 * std::f32::consts::PI / steps as f32;
                    let hop = [0., 0.55, 1., 0.55][(step % 4) as usize];
                    let eating = motion == Motion::Eat && step < 6;
                    let pose = if eating {
                        1
                    } else if hop == 1. {
                        4
                    } else {
                        2 + (step / 2) % 2
                    };
                    i.set_pet_frame(if run && step < 12 { pose + 3 } else { pose });
                    i.set_pet_travel(if run { 98. * phase.sin().powi(2) } else { 0. });
                    i.set_pet_lift(
                        hop * if eating {
                            -3.
                        } else if opened {
                            7.
                        } else {
                            4.
                        },
                    );
                })
            });
    }
}
