//! Locale is selected once at each capture cycle. The standby process can
//! receive a new CLI settings snapshot without restarting or changing any
//! wire command/accelerator. The shared helper handles the environment and
//! locale tags; tests select a locale per thread so parallel English layout
//! regression tests cannot race the Russian layout tests.
pub use prisc_ipc::language::UiLanguage;
use winit::keyboard::{KeyCode, PhysicalKey};

pub fn select(tag: Option<&str>) {
    match tag {
        Some(tag) => prisc_ipc::language::set_override(UiLanguage::from_tag(tag)),
        None => prisc_ipc::language::clear_override(),
    }
}

#[cfg(not(test))]
pub fn current() -> UiLanguage {
    prisc_ipc::language::current()
}

#[cfg(test)]
thread_local! {
    static TEST_LANGUAGE: std::cell::Cell<UiLanguage> = const { std::cell::Cell::new(UiLanguage::English) };
}
#[cfg(test)]
pub fn current() -> UiLanguage {
    TEST_LANGUAGE.with(|language| language.get())
}
#[cfg(test)]
pub fn with_test_language<T>(language: UiLanguage, f: impl FnOnce() -> T) -> T {
    struct Reset(UiLanguage);
    impl Drop for Reset {
        fn drop(&mut self) {
            TEST_LANGUAGE.with(|language| language.set(self.0));
        }
    }
    let _reset = Reset(TEST_LANGUAGE.with(|current| current.replace(language)));
    f()
}

pub fn text<'a>(en: &'a str, ru: &'a str) -> &'a str {
    current().text(en, ru)
}

/// The physical Latin hotkey remains the action identity. A Russian layout
/// often reports a Cyrillic logical key for the same key press; map only that
/// case back to its physical Latin position. Other Latin and non-Russian
/// keyboard layouts keep their historic logical-key behaviour.
pub fn accelerator_char(logical: &str, physical: PhysicalKey) -> Option<char> {
    let c = logical.chars().next()?;
    if c.is_ascii_alphabetic() {
        return Some(c.to_ascii_lowercase());
    }
    if !matches!(c, '\u{0400}'..='\u{052f}') {
        return Some(c);
    }
    let PhysicalKey::Code(code) = physical else { return None };
    Some(match code {
        KeyCode::KeyA => 'a', KeyCode::KeyB => 'b', KeyCode::KeyC => 'c', KeyCode::KeyD => 'd',
        KeyCode::KeyE => 'e', KeyCode::KeyF => 'f', KeyCode::KeyG => 'g', KeyCode::KeyH => 'h',
        KeyCode::KeyI => 'i', KeyCode::KeyJ => 'j', KeyCode::KeyK => 'k', KeyCode::KeyL => 'l',
        KeyCode::KeyM => 'm', KeyCode::KeyN => 'n', KeyCode::KeyO => 'o', KeyCode::KeyP => 'p',
        KeyCode::KeyQ => 'q', KeyCode::KeyR => 'r', KeyCode::KeyS => 's', KeyCode::KeyT => 't',
        KeyCode::KeyU => 'u', KeyCode::KeyV => 'v', KeyCode::KeyW => 'w', KeyCode::KeyX => 'x',
        KeyCode::KeyY => 'y', KeyCode::KeyZ => 'z',
        _ => return None,
    })
}

/// Show both markings of the same physical key in the Russian UI. This is
/// presentation only; English accelerator identities are never looked up by
/// localized words or Unicode byte offsets.
pub fn key_legend(key: &str, language: UiLanguage) -> &str {
    if language != UiLanguage::Russian { return key; }
    match key {
        "A" => "A/Ф", "B" => "B/И", "C" => "C/С", "D" => "D/В", "E" => "E/У",
        "F" => "F/А", "G" => "G/П", "H" => "H/Р", "I" => "I/Ш", "J" => "J/О",
        "K" => "K/Л", "L" => "L/Д", "M" => "M/Ь", "N" => "N/Т", "O" => "O/Щ",
        "P" => "P/З", "Q" => "Q/Й", "R" => "R/К", "S" => "S/Ы", "T" => "T/Е",
        "U" => "U/Г", "V" => "V/М", "W" => "W/Ц", "X" => "X/Ч", "Y" => "Y/Н", "Z" => "Z/Я",
        _ => key,
    }
}

pub fn words(n: usize) -> &'static str {
    if current() != UiLanguage::Russian { return "words"; }
    match (n % 100, n % 10) {
        (11..=14, _) => "слов",
        (_, 1) => "слово",
        (_, 2..=4) => "слова",
        _ => "слов",
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn cyrillic_keyboard_keeps_latin_accelerators() {
        let code = |c| PhysicalKey::Code(c);
        assert_eq!(accelerator_char("у", code(KeyCode::KeyE)), Some('e'));
        assert_eq!(accelerator_char("М", code(KeyCode::KeyV)), Some('v'));
        assert_eq!(accelerator_char("с", code(KeyCode::KeyC)), Some('c'));
        assert_eq!(accelerator_char("ы", code(KeyCode::KeyS)), Some('s'));
        assert_eq!(accelerator_char("Q", code(KeyCode::KeyA)), Some('q')); // AZERTY
        assert_eq!(accelerator_char("ч", code(KeyCode::KeyX)), Some('x'));
        assert_eq!(accelerator_char("!", code(KeyCode::KeyX)), Some('!'));
        assert_eq!(key_legend("E", UiLanguage::Russian), "E/У");
    }
    #[test]
    fn russian_word_count_and_scoped_locale() {
        with_test_language(UiLanguage::Russian, || {
            assert_eq!(words(1), "слово"); assert_eq!(words(2), "слова");
            assert_eq!(words(11), "слов"); assert_eq!(words(22), "слова");
            assert_eq!(text("Edit", "Редактор"), "Редактор");
        });
        assert_eq!(text("Edit", "Редактор"), "Edit");
    }
}
