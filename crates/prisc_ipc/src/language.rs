//! Presentation-only language selection shared by PriscRu's native helpers.
//! The parent forwards its UI language to child processes. A warm capture
//! helper can apply its explicit per-capture override without mutating the
//! process environment. Never use translated strings as protocol identifiers.

use std::sync::atomic::{AtomicU8, Ordering};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub enum UiLanguage {
    Russian = 1,
    English = 2,
}

impl UiLanguage {
    /// Recognise English, including regional tags, and otherwise use the
    /// personal fork's Russian default.
    pub fn from_tag(tag: &str) -> Self {
        let primary = tag.trim().split(['-', '_']).next().unwrap_or("");
        if primary.eq_ignore_ascii_case("en") {
            Self::English
        } else {
            Self::Russian
        }
    }

    pub const fn is_russian(self) -> bool {
        matches!(self, Self::Russian)
    }

    pub const fn text<'a>(self, english: &'a str, russian: &'a str) -> &'a str {
        match self {
            Self::English => english,
            Self::Russian => russian,
        }
    }
}

// Read by both the UI and worker threads of a warm native helper. Zero means
// no explicit override: use the language inherited from the managed parent.
static OVERRIDE: AtomicU8 = AtomicU8::new(0);

/// Warm helpers set this from the capture's own explicit language argument.
pub fn set_override(language: UiLanguage) {
    OVERRIDE.store(language as u8, Ordering::Release);
}

/// Reset to the forwarded process language if no per-operation choice exists.
pub fn clear_override() {
    OVERRIDE.store(0, Ordering::Release);
}

pub fn current() -> UiLanguage {
    match OVERRIDE.load(Ordering::Acquire) {
        1 => UiLanguage::Russian,
        2 => UiLanguage::English,
        _ => UiLanguage::from_tag(&std::env::var(crate::env::UI_LANGUAGE).unwrap_or_default()),
    }
}

pub fn text<'a>(english: &'a str, russian: &'a str) -> &'a str {
    current().text(english, russian)
}

/// Render the selected literal with Rust's compile-checked format arguments.
/// Both variants must have identical argument requirements.
#[macro_export]
macro_rules! ui_format {
    ($english:literal, $russian:literal $(, $($args:tt)*)?) => {
        if $crate::language::current().is_russian() {
            format!($russian $(, $($args)*)?)
        } else {
            format!($english $(, $($args)*)?)
        }
    };
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn language_tags_and_fork_default() {
        for tag in ["en", "EN", "en-US", "en_GB", " en "] {
            assert_eq!(UiLanguage::from_tag(tag), UiLanguage::English);
        }
        for tag in ["", "ru", "ru-RU", "de-DE", "unknown"] {
            assert_eq!(UiLanguage::from_tag(tag), UiLanguage::Russian);
        }
        assert_eq!(UiLanguage::English.text("Text", "Текст"), "Text");
        assert_eq!(UiLanguage::Russian.text("Text", "Текст"), "Текст");
    }

    #[test]
    fn explicit_warm_override_and_formatting() {
        let n = 7;
        set_override(UiLanguage::Russian);
        assert!(current().is_russian());
        assert_eq!(crate::ui_format!("Error {n}", "Ошибка {n}"), "Ошибка 7");
        assert_eq!(crate::ui_format!("File {}", "Файл {}", 2), "Файл 2");
        set_override(UiLanguage::English);
        assert_eq!(crate::ui_format!("Error {n}", "Ошибка {n}"), "Error 7");
        clear_override();
    }
}
