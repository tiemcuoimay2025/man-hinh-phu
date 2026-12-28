use super::*;
use std::io::{Read, Seek, SeekFrom};
use windows_sys::Win32::{
    NetworkManagement::IpHelper::*,
    Networking::WinHttp::*,
    Storage::FileSystem::GetDiskFreeSpaceExW,
    System::{SystemInformation::*, Threading::GetSystemTimes},
};
pub fn speed(x: f64) -> String {
    if x >= 1048576. {
        format!("{:.1} MB/s", x / 1048576.)
    } else {
        format!("{:.0} KB/s", x / 1024.)
    }
}
#[derive(Default)]
pub struct Machine {
    last: Option<(u64, u64, u64, u64, u64)>,
    gpu: Option<([u64; 64], u64)>,
}
unsafe extern "C" {
    fn read_gpu(nodes: *mut u64, stats: *mut u64) -> u32;
}
impl Machine {
    pub fn sample(&mut self, b: &Board, c: &Value) -> (f64, f64, f64) {
        unsafe {
            let mut items = vec![];
            let mut add = |key: &str, label: &str, n: f64, detail: String, tint: u32| {
                if on(c, key) {
                    items.push(MeterData {
                        name: label.into(),
                        display: if n.is_finite() {
                            format!("{:.0}{}", n, if key == "Temperature" { "°C" } else { "%" })
                                .into()
                        } else {
                            "—".into()
                        },
                        detail: detail.into(),
                        tint: color(tint),
                        value: if n.is_finite() { n as f32 } else { 0. },
                    })
                }
            };
            let mut i = FILETIME::default();
            let mut k = i;
            let mut u = i;
            GetSystemTimes(&mut i, &mut k, &mut u);
            let ft = |f: FILETIME| ((f.dwHighDateTime as u64) << 32) + f.dwLowDateTime as u64;
            let idle = ft(i);
            let total = ft(k) + ft(u);
            let now = GetTickCount64();
            let (mut rx, mut tx) = (0u64, 0u64);
            let mut tbl = std::ptr::null_mut();
            if on(c, "Network") && GetIfTable2(&mut tbl) == 0 {
                for r in
                    std::slice::from_raw_parts((*tbl).Table.as_ptr(), (*tbl).NumEntries as usize)
                {
                    if r.OperStatus == 1
                        && (r.Type == 6 || r.Type == 71)
                        && r.InterfaceAndOperStatusFlags._bitfield & 1 == 1
                    {
                        rx += r.InOctets;
                        tx += r.OutOctets
                    }
                }
                FreeMibTable(tbl.cast());
            }
            let mut cpu = f64::NAN;
            if let Some((id, tt, x, y, t)) = self.last {
                if total > tt {
                    cpu = (100. - 100. * idle.saturating_sub(id) as f64 / (total - tt) as f64)
                        .clamp(0., 100.)
                }
                let dt = (now - t).max(1) as f64 / 1000.;
                if on(c, "Network") {
                    b.set_down(format!("↓  {}", speed(rx.saturating_sub(x) as f64 / dt)).into());
                    b.set_up(format!("↑  {}", speed(tx.saturating_sub(y) as f64 / dt)).into())
                }
            }
            self.last = Some((idle, total, rx, tx, now));
            add(
                "Cpu",
                "CPU",
                cpu,
                format!(
                    "{} luồng",
                    std::thread::available_parallelism().map_or(1, usize::from)
                ),
                0x91aed9,
            );
            let mut mem = MEMORYSTATUSEX::default();
            mem.dwLength = std::mem::size_of_val(&mem) as u32;
            GlobalMemoryStatusEx(&mut mem);
            let gb = 1073741824.;
            let ram = 100. * (mem.ullTotalPhys - mem.ullAvailPhys) as f64 / mem.ullTotalPhys as f64;
            add(
                "Ram",
                "RAM",
                ram,
                format!(
                    "{:.1} / {:.0} GB",
                    (mem.ullTotalPhys - mem.ullAvailPhys) as f64 / gb,
                    mem.ullTotalPhys as f64 / gb
                ),
                0xb2a2d8,
            );
            let (mut gpu, mut temp, mut desc) = (f64::NAN, f64::NAN, String::new());
            if on(c, "Gpu") || on(c, "Temperature") || on(c, "GpuAlert") {
                let mut nodes = [0u64; 64];
                let mut stats = [0u64; 4];
                let n = read_gpu(nodes.as_mut_ptr(), stats.as_mut_ptr()) as usize;
                if let Some((old, prev)) = self.gpu {
                    if n > 0 && now > prev {
                        let busy = (0..n)
                            .map(|i| nodes[i].saturating_sub(old[i]))
                            .max()
                            .unwrap_or_default();
                        gpu = (busy as f64 / ((now - prev) as f64 * 100.)).min(100.);
                    }
                }
                self.gpu = Some((nodes, now));
                if stats[0] != 0 {
                    desc = format!(
                        "{:.1} / {:.0} GB",
                        stats[1] as f64 / gb,
                        stats[0] as f64 / gb
                    )
                }
                if (1..=1500).contains(&stats[2]) {
                    temp = stats[2] as f64 / 10.;
                    b.set_fan(format!("Quạt GPU   {} RPM", stats[3]).into())
                }
            }
            add("Gpu", "GPU", gpu, desc, 0x76bda7);
            add("Temperature", "Nhiệt độ", temp, "GPU".into(), 0xddb57b);
            b.set_meters(model(items));
            if on(c, "Uptime") {
                let m = now / 60000;
                b.set_uptime(
                    format!("{} ngày  {} giờ  {} phút", m / 1440, m / 60 % 24, m % 60).into(),
                )
            }
            let (mut size, mut free) = (0, 0);
            let drive = std::env::var("SystemDrive").unwrap_or("C:".into());
            if on(c, "Disk")
                && GetDiskFreeSpaceExW(
                    wide(&format!("{drive}\\")).as_ptr(),
                    std::ptr::null_mut(),
                    &mut size,
                    &mut free,
                ) != 0
                && size != 0
            {
                b.set_disk(
                    format!(
                        "{drive}   {:.0} / {:.0} GB",
                        (size - free) as f64 / gb,
                        size as f64 / gb
                    )
                    .into(),
                );
                b.set_dpercent(100. * (size - free) as f32 / size as f32)
            }
            (cpu, ram, temp)
        }
    }
}
struct Http(*mut std::ffi::c_void);
impl Drop for Http {
    fn drop(&mut self) {
        unsafe {
            WinHttpCloseHandle(self.0);
        }
    }
}
fn http(p: *mut std::ffi::c_void) -> Option<Http> {
    (!p.is_null()).then(|| Http(p))
}
fn fetch(url: &str) -> Option<Value> {
    serde_json::from_slice(&fetch_bytes(url)?).ok()
}
fn fetch_bytes(url: &str) -> Option<Vec<u8>> {
    unsafe {
        let secure = url.starts_with("https://");
        let rest = url.split_once("://")?.1;
        let (host, path) = rest.split_once('/').unwrap_or((rest, ""));
        let (host, port) = match host.rsplit_once(':') {
            Some((h, p)) => (h, p.parse().ok()?),
            None => (host, if secure { 443 } else { 80 }),
        };
        if host.contains('@')
            || (!secure
                && (!url.starts_with("http://") || !matches!(host, "127.0.0.1" | "localhost")))
        {
            return None;
        }
        let n = std::ptr::null();
        let a = http(WinHttpOpen(
            wide("ManHinhPhu/1.0").as_ptr(),
            WINHTTP_ACCESS_TYPE_DEFAULT_PROXY,
            n,
            n,
            0,
        ))?;
        WinHttpSetTimeouts(a.0, 3500, 4500, 4500, 5500);
        let conn = http(WinHttpConnect(a.0, wide(host).as_ptr(), port, 0))?;
        let q = http(WinHttpOpenRequest(
            conn.0,
            wide("GET").as_ptr(),
            wide(&format!("/{path}")).as_ptr(),
            n,
            n,
            std::ptr::null(),
            if secure { WINHTTP_FLAG_SECURE } else { 0 },
        ))?;
        if WinHttpSendRequest(q.0, n, 0, std::ptr::null(), 0, 0, 0) == 0
            || WinHttpReceiveResponse(q.0, std::ptr::null_mut()) == 0
        {
            return None;
        }
        let mut data = Vec::new();
        let mut buf = [0u8; 8192];
        let mut count = 0;
        loop {
            if WinHttpReadData(q.0, buf.as_mut_ptr().cast(), 8192, &mut count) == 0 {
                return None;
            }
            if count == 0 {
                break;
            }
            data.extend_from_slice(&buf[..count as usize]);
            if data.len() > 262144 {
                return None;
            }
        }
        Some(data)
    }
}
pub fn cover(id: String) {
    if id.len() != 11
        || !id
            .bytes()
            .all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
    {
        return;
    }
    std::thread::spawn(move || {
        let Some(data) = fetch_bytes(&format!("https://i.ytimg.com/vi/{id}/mqdefault.jpg")) else {
            return;
        };
        let mut reader =
            image::ImageReader::with_format(std::io::Cursor::new(data), image::ImageFormat::Jpeg);
        let mut limits = image::Limits::default();
        limits.max_image_width = Some(640);
        limits.max_image_height = Some(480);
        reader.limits(limits);
        let Ok(img) = reader.decode() else { return };
        let rgb = img.to_rgb8();
        let _ = slint::invoke_from_event_loop(move || {
            with(|a| {
                if a.cover_id == id {
                    let pixels = slint::SharedPixelBuffer::<slint::Rgb8Pixel>::clone_from_slice(
                        rgb.as_raw(),
                        rgb.width(),
                        rgb.height(),
                    );
                    a.i.set_cover(slint::Image::from_rgb8(pixels));
                    a.i.set_has_cover(true);
                }
            })
        });
    });
}
pub fn weather(b: slint::Weak<Board>, c: Value) {
    std::thread::spawn(move || {
        let lat = c["Latitude"].as_f64().unwrap_or(21.0285);
        let lon = c["Longitude"].as_f64().unwrap_or(105.8542);
        let w=fetch(&format!("https://api.open-meteo.com/v1/forecast?latitude={lat:.5}&longitude={lon:.5}&current=temperature_2m,relative_humidity_2m,is_day,weather_code,wind_speed_10m&hourly=uv_index&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1")).unwrap_or_default();
        let _ = b.upgrade_in_event_loop(move |b| {
            let t = &w["current"];
            let d = &w["daily"];
            let Some(temp) = t["temperature_2m"].as_f64() else {
                b.set_weather("Chưa có dữ liệu".into());
                return;
            };
            let hr = txt(t, "time")
                .get(11..13)
                .and_then(|s| s.parse::<usize>().ok())
                .unwrap_or(0);
            b.set_temp(format!("{temp:.0}°C").into());
            b.set_wet(fmt(&t["relative_humidity_2m"], "%").into());
            b.set_wind(fmt(&t["wind_speed_10m"], " km/h").into());
            b.set_uv(fmt(&w["hourly"]["uv_index"][hr], "").into());
            b.set_maxmin(
                format!(
                    "↑ {}   ↓ {}",
                    fmt(&d["temperature_2m_max"][0], "°"),
                    fmt(&d["temperature_2m_min"][0], "°")
                )
                .into(),
            );
            b.set_weather(
                match t["weather_code"].as_i64() {
                    Some(0) => "Trời quang",
                    Some(1..=2) => "Ít mây",
                    Some(3) => "Nhiều mây",
                    Some(45..=48) => "Sương mù",
                    Some(51..=57) => "Mưa phùn",
                    Some(71..=77 | 85..=86) => "Tuyết",
                    Some(95..) => "Dông",
                    Some(_) => "Mưa",
                    _ => "—",
                }
                .into(),
            );
        });
    });
}
fn fmt(n: &Value, s: &str) -> String {
    n.as_f64()
        .map(|x| format!("{x:.0}{s}"))
        .unwrap_or("—".into())
}
pub struct Tunnel(pub Child);
impl Drop for Tunnel {
    fn drop(&mut self) {
        let _ = self.0.kill();
        let _ = self.0.wait();
    }
}
pub fn tunnel(c: &Value) -> Option<Tunnel> {
    let o = &c["Oracle"];
    let port = u16::try_from(o["Port"].as_u64()?).ok()?;
    let local = u16::try_from(o["LocalPort"].as_u64()?).ok()?;
    if txt(c, "VpsUrl") != format!("http://127.0.0.1:{local}/metrics") {
        return None;
    }
    let user = txt(o, "User");
    let host = txt(o, "Host");
    let key = txt(o, "KeyFile");
    if [user, host].iter().any(|s| {
        s.starts_with('-')
            || s.is_empty()
            || !s
                .bytes()
                .all(|c| c.is_ascii_alphanumeric() || b"_.:-".contains(&c))
    }) {
        return None;
    }
    let path = PathBuf::from(std::env::var_os("SystemRoot")?).join(r"System32\OpenSSH\ssh.exe");
    let mut cmd = Command::new(path); // DETACHED_PROCESS plus explicit null streams keeps batch-mode OpenSSH independent of conhost.
    cmd.creation_flags(0x00000008)
        .args(["-a", "-x", "-N", "-T", "-p", &port.to_string()]);
    if !key.is_empty() {
        cmd.args(["-o", "IdentitiesOnly=yes", "-i", key]);
    }
    for opt in [
        "BatchMode=yes",
        "ConnectTimeout=10",
        "StrictHostKeyChecking=yes",
        "ExitOnForwardFailure=yes",
        "ServerAliveInterval=20",
        "ServerAliveCountMax=3",
    ] {
        cmd.args(["-o", opt]);
    }
    cmd.args([
        "-L",
        &format!("127.0.0.1:{local}:127.0.0.1:18765"),
        &format!("{user}@{host}"),
    ])
    .stdin(Stdio::null())
    .stdout(Stdio::null())
    .stderr(Stdio::null())
    .spawn()
    .ok()
    .map(Tunnel)
}
pub fn vps(b: slint::Weak<Board>, url: String) {
    std::thread::spawn(move || {
        let v = if url.starts_with("ssh://") {
            task("direct")
        } else {
            fetch(&url)
        }
        .unwrap_or_default();
        let _ = b.upgrade_in_event_loop(move |b| {
            if v["cpu_percent"].is_null()
                && v["ram_total_gib"].is_null()
                && v["disk_total_gib"].is_null()
            {
                b.set_vstatus("Mất kết nối".into());
                return;
            }
            b.set_vstatus("●  Trực tuyến".into());
            b.set_vcpu(fmt(&v["cpu_percent"], "%").into());
            b.set_vcores(format!("CPU    ·    {} vCPU", fmt(&v["vcpu"], "")).into());
            let pair = |k: &str| {
                let x = v[format!("{k}_used_gib")].as_f64();
                let y = v[format!("{k}_total_gib")].as_f64();
                match (x, y) {
                    (Some(a), Some(t)) if t > 0. => {
                        (format!("{a:.1} / {t:.1} GB"), (a / t * 100.) as f32)
                    }
                    _ => ("—".into(), 0.),
                }
            };
            let (r, m) = pair("ram");
            let (d, p) = pair("disk");
            b.set_vram(r.into());
            b.set_vdisk(d.into());
            b.set_vmem(m);
            b.set_vused(p);
            if let Some(cpu) = v["cpu_percent"].as_f64() {
                let mut graph: Vec<_> = b.get_graph().iter().collect();
                graph.push(cpu as f32);
                if graph.len() > 30 {
                    graph.remove(0);
                }
                b.set_graph(model(graph));
            }
            let rate = |k: &str| v[k].as_f64().map(speed).unwrap_or("—".into());
            b.set_vnet(
                format!(
                    "↓ {}      ↑ {}",
                    rate("rx_bytes_per_second"),
                    rate("tx_bytes_per_second")
                )
                .into(),
            );
            let info = v["services"]
                .as_object()
                .map(|s| {
                    s.iter()
                        .take(4)
                        .map(|(k, x)| format!("{} {k}", if x == true { "●" } else { "○" }))
                        .collect::<Vec<_>>()
                        .join("  ")
                })
                .unwrap_or_default();
            b.set_vservices(
                if info.is_empty() {
                    format!("Uptime   {} ngày", fmt(&v["uptime_days"], ""))
                } else {
                    info
                }
                .into(),
            );
        });
    });
}
pub fn codex() -> Option<Value> {
    let sessions = std::env::var_os("CODEX_HOME")
        .map(PathBuf::from)
        .unwrap_or(PathBuf::from(std::env::var_os("USERPROFILE")?).join(".codex"))
        .join("sessions");
    for n in 0..14 {
        let d = Local::now().date_naive() - chrono::Duration::days(n);
        let Ok(dir) = fs::read_dir(sessions.join(d.format("%Y/%m/%d").to_string())) else {
            continue;
        };
        let mut paths: Vec<_> = dir
            .flatten()
            .filter(|f| f.path().extension().is_some_and(|v| v == "jsonl"))
            .collect();
        paths.sort_by_key(|f| std::cmp::Reverse(f.metadata().and_then(|m| m.modified()).ok()));
        for e in paths.into_iter().take(18) {
            let Ok(mut f) = fs::File::open(e.path()) else {
                continue;
            };
            let pos = f.metadata().ok()?.len().saturating_sub(786432);
            let _ = f.seek(SeekFrom::Start(pos));
            let mut data = Vec::new();
            let _ = f.take(786432).read_to_end(&mut data);
            for line in data.rsplit(|c| *c == 10).filter(|l| l.len() < 16384) {
                if !line.windows(11).any(|w| w == b"token_count") {
                    continue;
                }
                if let Ok(v) = serde_json::from_slice::<Value>(line) {
                    let p = &v["payload"];
                    let l = &p["rate_limits"];
                    if v["type"] == "event_msg"
                        && p["type"] == "token_count"
                        && matches!(txt(l, "limit_id"), "codex" | "")
                        && l.is_object()
                    {
                        return Some(l.clone());
                    }
                }
            }
        }
    }
    None
}
use windows_sys::Win32::Foundation::FILETIME;
