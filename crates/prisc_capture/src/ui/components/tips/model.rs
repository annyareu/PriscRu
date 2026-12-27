//! Static content for the Tips & Hotkeys panel.
//!
//! Everything except the three runtime-populated strings (hovered
//! window title, hovered monitor name, hovered pixel RGB) is declared
//! here as compile-time constants. Layout math reads this table to
//! measure the longest row and size the panel accordingly.

/// The accent-colored title bar text.
pub const TITLE: &str = "Tips & Hotkeys";
pub fn title() -> &'static str { crate::language::text(TITLE, "Подсказки и горячие клавиши") }

/// A single body row: a one-character hotkey label followed by the
/// description text, each in its own column (`DxScreenCapture.cpp:746-752`).
pub struct TipRow {
    pub hotkey: &'static str,
    /// `{window}` is substituted with `AppContext.hovered_window_title`,
    /// `{monitor}` with `AppContext.hovered_monitor_name`. No substitution
    /// for rows that don't contain a placeholder.
    pub description_template: &'static str,
    description_ru: &'static str,
}

impl TipRow {
    const fn new(hotkey: &'static str, description_template: &'static str, description_ru: &'static str) -> Self {
        Self {
            hotkey,
            description_template,
            description_ru,
        }
    }
    pub fn description(&self) -> &'static str { crate::language::text(self.description_template, self.description_ru) }
}

/// The top block of body rows, above the color-sampler row.
/// `DxScreenCapture.cpp:746-749`.
pub const TIPS_TOP: &[TipRow] = &[
    TipRow::new("-", "Scroll to zoom!", "Колесо мыши — масштаб"),
    TipRow::new("W", "Select {window}", "Выбрать {window}"),
    TipRow::new("F", "Select monitor {monitor}", "Выбрать монитор {monitor}"),
    TipRow::new("A", "Select all monitors", "Выбрать все мониторы"),
];

/// The bottom block of body rows, below the color-sampler row.
/// `DxScreenCapture.cpp:750,752`.
pub const TIPS_BOTTOM: &[TipRow] = &[
    TipRow::new("M", "Toggle cursor in screenshot", "Курсор на снимке вкл./выкл."),
    TipRow::new("D", "Toggle debug stats", "Показать / скрыть диагностику"),
    TipRow::new("T", "Cycle tips display", "Переключить подсказки"),
    TipRow::new("Q", "Toggle cursor/crosshair", "Переключить курсор / прицел"),
];

/// Hotkey label for the color-sampler row. The description is computed
/// from `AppContext.hovered_pixel_bgra` at bake time.
pub const COLOR_ROW_HOTKEY: &str = "H";

/// Fallback string when no window / monitor is under the cursor, matching
/// `DxScreenCapture.cpp` which uses the string "n/a" in the same case.
pub const FALLBACK: &str = "n/a";

/// Max characters (inclusive) before the window title is truncated with an
/// ellipsis. Keeps long titles from expanding the panel beyond `MIN_PANEL_WIDTH`.
pub(crate) const WINDOW_TITLE_MAX: usize = 32;

/// Max characters (inclusive) before the monitor name is truncated.
pub(crate) const MONITOR_NAME_MAX: usize = 28;

pub(crate) fn truncate_ellipsis(s: &str, max_chars: usize) -> String {
    let mut iter = s.chars();
    let head: String = iter.by_ref().take(max_chars).collect();
    if iter.next().is_some() {
        let mut out: String = head
            .chars()
            .take(max_chars.saturating_sub(1))
            .collect();
        out.push('…');
        out
    } else {
        head
    }
}

/// Render the body of a single tip row (description only, without hotkey
/// or gap) with runtime substitutions applied.
pub fn render_description(template: &str, hovered_window: Option<&str>, hovered_monitor: Option<&str>) -> String {
    let window = hovered_window.map(|s| truncate_ellipsis(s, WINDOW_TITLE_MAX));
    let monitor = hovered_monitor.map(|s| truncate_ellipsis(s, MONITOR_NAME_MAX));
    template
        .replace("{window}", window.as_deref().unwrap_or(crate::language::text(FALLBACK, "нет")))
        .replace("{monitor}", monitor.as_deref().unwrap_or(crate::language::text(FALLBACK, "нет")))
}

#[cfg(test)]
mod localization_tests {
    use super::*;
    use crate::language::{with_test_language, UiLanguage};
    #[test]
    fn tips_translate_templates_not_window_or_monitor_names() {
        with_test_language(UiLanguage::Russian, || {
            assert_eq!(title(), "Подсказки и горячие клавиши");
            assert_eq!(render_description(TIPS_TOP[1].description(), Some("Notepad"), None), "Выбрать Notepad");
            assert_eq!(render_description(TIPS_TOP[2].description(), None, Some("DELL U2723")), "Выбрать монитор DELL U2723");
            assert_eq!(render_description(TIPS_TOP[1].description(), None, None), "Выбрать нет");
        });
    }
}
