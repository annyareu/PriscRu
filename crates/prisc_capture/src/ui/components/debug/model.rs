//! Debug-panel content models.
//!
//! Two structs (`MonitorPanelData`, `PrimaryPanelData`) hold everything
//! the two debug panels display.

use std::fmt::{Arguments, Write};
use std::time::Duration;

use egui::Color32;

use crate::telemetry::perf::{PerfSnapshot, PerfStats, Series};
use crate::telemetry::startup::StartupTimings;
use prisc_shared::geometry::{RectExt, ScreenPointF, ScreenRect};

pub const COLOR_WHITE: Color32 = Color32::WHITE;

macro_rules! localized_line {
    ($out:expr, $en:literal, $ru:literal $(, $($args:tt)*)?) => {{
        if crate::language::current() == crate::language::UiLanguage::Russian {
            $out.push(format_args!($ru $(, $($args)*)?));
        } else {
            $out.push(format_args!($en $(, $($args)*)?));
        }
    }};
}


/// Reusable line buffer with per-line color. Holds `Vec<String>` across
/// frames so the debug panel's per-line `format!` calls can write into
/// existing allocations via `String::clear()` + `write!`. After the first
/// few frames no allocation happens unless the rendered text grows (which
/// it doesn't in steady state).
pub struct LineBuf {
    lines: Vec<String>,
    colors: Vec<Color32>,
    len: usize,
}

impl LineBuf {
    pub fn new() -> Self {
        Self {
            lines: Vec::with_capacity(20),
            colors: Vec::with_capacity(20),
            len: 0,
        }
    }

    pub fn reset(&mut self) {
        self.len = 0;
    }

    pub fn push(&mut self, args: Arguments<'_>) {
        self.push_colored(args, COLOR_WHITE);
    }

    pub fn push_colored(&mut self, args: Arguments<'_>, color: Color32) {
        if self.lines.len() <= self.len {
            self.lines.push(String::new());
            self.colors.push(COLOR_WHITE);
        }
        let s = &mut self.lines[self.len];
        s.clear();
        let _ = s.write_fmt(args);
        self.colors[self.len] = color;
        self.len += 1;
    }

    pub fn push_empty(&mut self) {
        if self.lines.len() <= self.len {
            self.lines.push(String::new());
            self.colors.push(COLOR_WHITE);
        }
        self.lines[self.len].clear();
        self.colors[self.len] = COLOR_WHITE;
        self.len += 1;
    }

    /// The lines written since the last `reset`, each with its colour.
    pub fn iter(&self) -> impl Iterator<Item = (&str, Color32)> {
        self.lines[..self.len]
            .iter()
            .map(String::as_str)
            .zip(self.colors[..self.len].iter().copied())
    }
}

fn local_bool(value: bool) -> &'static str {
    if value { crate::language::text("true", "да") } else { crate::language::text("false", "нет") }
}

fn write_stats_row(out: &mut LineBuf, label: &str, s: PerfStats) {
    write_stats_row_colored(out, label, s, COLOR_WHITE);
}

fn write_stats_row_colored(out: &mut LineBuf, label: &str, s: PerfStats, color: Color32) {
    const LABEL_WIDTH: usize = 7;
    if s.count == 0 {
        out.push(format_args!("{:<width$} {}", label, crate::language::text("n/a", "н/д"), width = LABEL_WIDTH));
        return;
    }
    out.push_colored(
        format_args!(
            "{:<width$} p50 {:>5.2}  p95 {:>5.2}  p99 {:>5.2}  low1 {:>5.2}",
            label,
            s.p50_ms,
            s.p95_ms,
            s.p99_ms,
            s.low1_ms,
            width = LABEL_WIDTH,
        ),
        color,
    );
}

/// Green→yellow→red gradient based on `t` in [0, 1].
fn budget_color(t: f32) -> Color32 {
    let t = t.clamp(0.0, 1.0);
    let r = (2.0 * t).min(1.0);
    let g = (2.0 * (1.0 - t)).min(1.0);
    Color32::from_rgb((r * 255.0) as u8, (g * 255.0) as u8, 0x00)
}

/// Format helper: wall-clock duration as "x.xx ms" (two decimals).
struct DisplayMs(Duration);

impl std::fmt::Display for DisplayMs {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(f, "{:.2}{}", self.0.as_secs_f64() * 1000.0, crate::language::text("ms", " мс"))
    }
}

fn phase_between(end: Option<Duration>, start: Option<Duration>) -> Option<Duration> {
    match (end, start) {
        (Some(end), Some(start)) => Some(end.saturating_sub(start)),
        (Some(end), None) => Some(end),
        _ => None,
    }
}

/// Format helper: wall-clock duration as "1h02m03s" / "2m03s" / "5s".
struct DisplaySessionElapsed(Duration);

impl std::fmt::Display for DisplaySessionElapsed {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        let secs = self.0.as_secs();
        let h = secs / 3600;
        let m = (secs / 60) % 60;
        let s = secs % 60;
        if h > 0 {
            write!(f, "{}{}{:02}{}{:02}{}", h, crate::language::text("h", "ч"), m, crate::language::text("m", "м"), s, crate::language::text("s", "с"))
        } else if m > 0 {
            write!(f, "{}{}{:02}{}", m, crate::language::text("m", "м"), s, crate::language::text("s", "с"))
        } else {
            write!(f, "{}{}", s, crate::language::text("s", "с"))
        }
    }
}

/// Format helper for a `ScreenRect` as "RECT[x, y, w, h]".
struct DisplayRect(ScreenRect);

impl std::fmt::Display for DisplayRect {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        let r = self.0;
        write!(f, "{}[{}, {}, {}, {}]", crate::language::text("RECT", "РАМКА"), r.left(), r.top(), r.width(), r.height())
    }
}

/// Everything rendered in the top-left "Monitor Info" panel.
pub struct MonitorPanelData<'a> {
    pub index: usize,
    pub name: &'a str,
    pub is_primary: bool,
    pub adapter: &'a str,
    /// `(process_usage_bytes, budget_bytes)` on this worker's adapter.
    pub vram: Option<(u64, u64)>,
    pub dpi: u32,
    pub bounds: ScreenRect,
    pub time_to_first_render: Option<Duration>,
    pub perf: &'a PerfSnapshot,
    pub target_period: Option<Duration>,
}

impl<'a> MonitorPanelData<'a> {
    pub fn write_lines(&self, out: &mut LineBuf) {
        out.reset();

        if self.is_primary {
            localized_line!(out, "{}: {} (PRIMARY)", "{}: {} (ОСНОВНОЙ)", self.index, self.name);
        } else {
            out.push(format_args!("{}: {}", self.index, self.name));
        }
        out.push(format_args!("{}", self.adapter));
        match self.vram {
            Some((used, budget)) => localized_line!(out, "vram {}", "Видеопамять {}", super::resources::DisplayMb(used, budget)),
            None => localized_line!(out, "vram n/a", "Видеопамять н/д"),
        }
        match self.target_period {
            Some(p) => {
                let hz = 1.0 / p.as_secs_f64();
                localized_line!(out, "dpi: {}  refresh: {:.0} Hz", "DPI: {}  частота: {:.0} Гц", self.dpi, hz);
            }
            None => localized_line!(out, "dpi: {}", "DPI: {}", self.dpi),
        }
        localized_line!(out, "pos: {}", "Позиция: {}", DisplayRect(self.bounds));
        match self.time_to_first_render {
            Some(d) => localized_line!(out, "first render: {}", "Первый кадр: {}", DisplayMs(d)),
            None => localized_line!(out, "first render: ...", "Первый кадр: ..."),
        }
        out.push_empty();

        let overall = self.perf.overall;
        let recent_ms = self.perf.recent_overall_avg.as_secs_f64() * 1000.0;
        let fps = if recent_ms > 0.0 { 1000.0 / recent_ms } else { 0.0 };
        let low1_fps = if overall.low1_ms > 0.0 { 1000.0 / overall.low1_ms } else { 0.0 };
        let session = &self.perf.session;
        localized_line!(out, "fps: {:04.0}  1%low: {:04.0}  dropped: {}  session: {}", "кадр/с: {:04.0}  1% мин.: {:04.0}  пропущено: {}  сеанс: {}",
            fps,
            low1_fps,
            session.drops,
            DisplaySessionElapsed(session.started.elapsed()),
        );

        let count = self.perf.sample_count;
        let secs = self.perf.sample_time_secs;
        if secs > 0.0 {
            localized_line!(out, "samples: {} ({:.0}s)", "Замеров: {} ({:.0} с)", count, secs);
        } else {
            localized_line!(out, "samples: {}", "Замеров: {}", count);
        }
        out.push_empty();

        let cpu_stats = self.perf.cpu;
        write_stats_row(out, crate::language::text("cpu", "ЦП"), cpu_stats);
        let gpu_stats = self.perf.gpu;
        if gpu_stats.count > 0 {
            write_stats_row(out, crate::language::text("gpu", "ГП"), gpu_stats);
        } else {
            localized_line!(out, "gpu     n/a", "ГП      н/д");
        }

        // "overall" = total work time (cpu + gpu). Summing percentiles
        // isn't strictly correct but close enough for a debug readout.
        let work = if gpu_stats.count > 0 {
            PerfStats {
                p50_ms: cpu_stats.p50_ms + gpu_stats.p50_ms,
                p95_ms: cpu_stats.p95_ms + gpu_stats.p95_ms,
                p99_ms: cpu_stats.p99_ms + gpu_stats.p99_ms,
                low1_ms: cpu_stats.low1_ms + gpu_stats.low1_ms,
                count: cpu_stats.count.min(gpu_stats.count),
            }
        } else {
            cpu_stats
        };

        let budget_ms = self
            .target_period
            .map(|p| p.as_secs_f64() * 1000.0);
        let color = match budget_ms {
            Some(b) if b > 0.0 => budget_color((work.p50_ms / b) as f32),
            _ => COLOR_WHITE,
        };
        write_stats_row_colored(out, crate::language::text("overall", "всего"), work, color);

        // Session footer
        out.push_empty();
        if session.seen[Series::Overall as usize] {
            let min = session.min_ms[Series::Overall as usize];
            let max = session.max_ms[Series::Overall as usize];
            localized_line!(out, "session overall: min {:.2}  max {:.2}  frames {}", "Сеанс: мин. {:.2}  макс. {:.2}  кадров {}",
                min, max, session.total_frames,
            );
        } else {
            localized_line!(out, "session frames: {}", "Кадров в сеансе: {}", session.total_frames);
        }
    }
}

/// Everything rendered in the top-right "Primary Debug" panel.
pub struct PrimaryPanelData<'a> {
    pub startup: &'a StartupTimings,
    pub zoom: f32,
    pub cursor: ScreenPointF,
    pub color_bgra: Option<[u8; 4]>,
    pub dragging: bool,
    pub captured: bool,
    pub selection: Option<ScreenRect>,
    pub hovered_window_title: Option<&'a str>,
    pub hovered_window_bounds: Option<ScreenRect>,
    pub hovered_window_index: Option<usize>,
    pub hovered_window_obstructed: bool,
    /// System-wide `(used_bytes, total_bytes)`.
    /// This process's working-set bytes.
    pub ram: Option<u64>,
    /// This process's video-memory usage across all adapters.
    pub vram_total: Option<u64>,
}

impl<'a> PrimaryPanelData<'a> {
    pub fn write_lines(&self, out: &mut LineBuf) {
        out.reset();

        let total = self.startup.total();
        localized_line!(out, "startup: {} total", "Запуск: {} всего", DisplayMs(total));

        let init_end = self.startup.t_initialize.get();

        if let Some(d) = phase_between(init_end, None) {
            localized_line!(out, "  initialize:      {}", "  Инициализация:   {}", DisplayMs(d));
        }

        let bg = &self.startup.background;
        let bg_start = init_end.unwrap_or(Duration::ZERO);
        let bg_gate = bg.gate();
        if let Some(d) = phase_between(bg_gate, Some(bg_start)) {
            localized_line!(out, "  background:      {}", "  Фоновые задачи:  {}", DisplayMs(d));
        }
        if let Some(d) = phase_between(bg.screenshot.get(), bg.screenshot_start.get()) {
            localized_line!(out, "    screenshot:    {}", "    Снимок:        {}", DisplayMs(d));
        }
        if let Some(d) = phase_between(bg.walker.get(), bg.walker_start.get()) {
            localized_line!(out, "    walker:        {}", "    Поиск окон:    {}", DisplayMs(d));
        }
        let multi = bg.workers.len() > 1;
        for (i, w) in bg.workers.iter().enumerate() {
            let suffix = if multi { format!("[{}]", i) } else { String::new() };
            let worker_start = w.prep_start.get().unwrap_or(bg_start);
            let worker_end = [
                w.render_prep.get(),
                w.upload.get(),
                w.surface_bind.get(),
                w.handoff.get(),
                w.first_render.get(),
            ]
            .into_iter()
            .flatten()
            .max();
            if let Some(d) = phase_between(worker_end, Some(worker_start)) {
                localized_line!(out, "    worker{}:      {}", "    Поток{}:       {}", suffix, DisplayMs(d));
            }
            if let Some(d) = phase_between(w.render_prep.get(), w.prep_start.get()) {
                localized_line!(out, "      prep:        {}", "      Подготовка:  {}", DisplayMs(d));
            }
            if let Some(d) = phase_between(w.prep_adapter.get(), w.prep_start.get()) {
                localized_line!(out, "        adapter:   {}", "        Адаптер:   {}", DisplayMs(d));
            }
            if let Some(d) = phase_between(w.prep_device.get(), w.prep_adapter.get()) {
                localized_line!(out, "        device:    {}", "        Устройство: {}", DisplayMs(d));
            }
            if let Some(d) = phase_between(w.prep_pipelines.get(), w.prep_device.get()) {
                localized_line!(out, "        pipes:     {}", "        Конвейеры: {}", DisplayMs(d));
            }
            // `prep_ui_pipelines` moved off the critical path onto the deferred
            // builder thread, so it is no longer a phase BETWEEN neighboring
            // critical-path marks: the build routinely outlives frame 0. Shown
            // as an absolute offset at the end of the worker's block — a delta
            // against `prep_pipelines` would report the deferred build as
            // critical-path time and print a child larger than the `worker{i}`
            // total that deliberately excludes it. Mirrors
            // `WorkerTimings::stages`.
            if let Some(d) = phase_between(w.upload.get(), w.upload_start.get()) {
                localized_line!(out, "      upload:      {}", "      Загрузка:    {}", DisplayMs(d));
            }
            if let Some(d) = phase_between(w.surface_bind.get(), w.surface_start.get()) {
                localized_line!(out, "      surface:     {}", "      Поверхность: {}", DisplayMs(d));
            }
            if let Some(d) = phase_between(w.handoff.get(), w.surface_bind.get()) {
                localized_line!(out, "      handoff:     {}", "      Передача:    {}", DisplayMs(d));
            }
            if let Some(d) = phase_between(w.first_render.get(), w.first_render_start.get()) {
                localized_line!(out, "      first render: {}", "      Первый кадр: {}", DisplayMs(d));
            }
            // An absolute offset from process start, not a delta — see the note
            // above the critical-path rows.
            if let Some(d) = w.prep_ui_pipelines.get() {
                localized_line!(out, "      deferred_ready@ {}", "      Отложенная подготовка@ {}", DisplayMs(d));
            }
        }

        if let Some(d) = phase_between(self.startup.t_window_create.get(), self.startup.t_window_create_start.get()) {
            localized_line!(out, "  window create:  {}", "  Создание окна:   {}", DisplayMs(d));
        }
        if let Some(d) = phase_between(self.startup.t_shown.get(), self.startup.t_show_start.get()) {
            localized_line!(out, "  shown:          {}", "  Отображение:     {}", DisplayMs(d));
        }
        out.push_empty();

        localized_line!(out, "zoom: {:.2}", "Масштаб: {:.2}", self.zoom);
        localized_line!(out, "mouse: {:.2}, {:.2}", "Мышь: {:.2}, {:.2}", self.cursor.x, self.cursor.y);
        match self.color_bgra {
            Some([b, g, r, _]) => localized_line!(out, "color: rgb({}, {}, {})", "Цвет: rgb({}, {}, {})", r, g, b),
            None => localized_line!(out, "color: rgb(-, -, -)", "Цвет: rgb(-, -, -)"),
        }
        localized_line!(out, "dragging: {}", "Перетаскивание: {}", local_bool(self.dragging));
        localized_line!(out, "captured: {}", "Захвачено: {}", local_bool(self.captured));
        match self.ram {
            Some(used) => localized_line!(out, "ram {}", "ОЗУ {}", super::resources::DisplayMbOne(used)),
            None => localized_line!(out, "ram n/a", "ОЗУ н/д"),
        }
        match self.vram_total {
            Some(used) => localized_line!(out, "vram {}", "Видеопамять {}", super::resources::DisplayMbOne(used)),
            None => localized_line!(out, "vram n/a", "Видеопамять н/д"),
        }
        match self.selection {
            Some(s) => localized_line!(out, "select: {}", "Выделение: {}", DisplayRect(s)),
            None => localized_line!(out, "select: (none)", "Выделение: (нет)"),
        }

        if let Some(title) = self.hovered_window_title {
            out.push_empty();
            localized_line!(out, "wnd_title: {}", "Заголовок окна: {}", TruncatedTitle(title, 60));
            if let Some(b) = self.hovered_window_bounds {
                localized_line!(out, "wnd_bounds: {}", "Границы окна: {}", DisplayRect(b));
            }
            if let Some(idx) = self.hovered_window_index {
                localized_line!(out, "wnd_index: {}  obstructed: {}", "Индекс окна: {}  перекрыто: {}", idx, local_bool(self.hovered_window_obstructed));
            }
        }
    }
}

/// Format helper that writes `s` straight into the formatter, truncating
/// to `max_chars` with an ellipsis.
struct TruncatedTitle<'a>(&'a str, usize);

impl<'a> std::fmt::Display for TruncatedTitle<'a> {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        let s = self.0;
        let max_chars = self.1;
        if s.chars().count() <= max_chars {
            f.write_str(s)
        } else {
            for ch in s.chars().take(max_chars.saturating_sub(1)) {
                f.write_char(ch)?;
            }
            f.write_char('…')
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::telemetry::perf::{PerfSnapshot, PerfTracker};
    use prisc_shared::geometry::ScreenRect;
    use std::sync::Arc;

    fn snapshot() -> PerfSnapshot {
        PerfTracker::new_with_refresh(60.0).snapshot(1, &Arc::from("Test Adapter"))
    }

    /// The monitor panel's row count is fixed: six identity rows, the two
    /// live summary rows, the three stats rows, the session footer and the
    /// three blank separators. The plot is drawn, not written.
    #[test]
    fn monitor_panel_writes_fifteen_rows() {
        let perf = snapshot();
        let data = MonitorPanelData {
            index: 0,
            name: r"\\.\DISPLAY1",
            is_primary: true,
            adapter: &perf.adapter_name,
            vram: Some((512 * 1024 * 1024, 4096 * 1024 * 1024)),
            dpi: 96,
            bounds: ScreenRect::from_xy_size(0, 0, 1920, 1080),
            time_to_first_render: Some(Duration::from_millis(42)),
            perf: &perf,
            target_period: perf.target_period,
        };
        let mut out = LineBuf::new();
        data.write_lines(&mut out);
        let lines: Vec<(&str, Color32)> = out.iter().collect();
        assert_eq!(lines.len(), 15, "{lines:?}");
        assert_eq!(lines[0].0, r"0: \\.\DISPLAY1 (PRIMARY)");
        assert_eq!(lines[1].0, "Test Adapter");
        assert_eq!(lines[6].0, "");
        // No samples yet, so every stats row reads n/a and the overall row
        // keeps the default colour.
        assert_eq!(lines[10].0, "cpu     n/a");
        assert_eq!(lines[11].0, "gpu     n/a");
        assert_eq!(lines[12].0, "overall n/a");
    }

    /// The `overall` row is the one coloured row: green well inside the
    /// frame budget, red past it.
    #[test]
    fn the_overall_row_is_coloured_against_the_frame_budget() {
        assert_eq!(budget_color(0.0), Color32::from_rgb(0, 255, 0));
        assert_eq!(budget_color(1.0), Color32::from_rgb(255, 0, 0));
        assert_eq!(budget_color(0.5), Color32::from_rgb(255, 255, 0));
    }
}
