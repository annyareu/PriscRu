//! Standard modified shortcuts are local to the capture tool. Bare letters keep
//! their existing accelerators; Ctrl+V/X must never inherit Video/Exit.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CaptureKeyboardContext {
    Selecting,
    Normal,
    Ocr,
    Blocked,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum StandardShortcut {
    SelectAll,
    Copy,
    Save,
}

/// The caller has already checked that the modifiers are exactly primary
/// (Ctrl/Cmd) with optional Shift. Ctrl+S and Ctrl+Shift+S both use the same
/// existing Save dialog: there is no previously saved document in capture mode.
pub fn standard_shortcut(context: CaptureKeyboardContext, c: char, shift: bool) -> Option<StandardShortcut> {
    use CaptureKeyboardContext::*;
    use StandardShortcut::*;
    match (context, c.to_ascii_lowercase(), shift) {
        (Selecting | Normal, 'a', false) => Some(SelectAll),
        (Normal | Ocr, 'c', false) => Some(Copy),
        (Normal, 's', _) => Some(Save),
        _ => None,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use CaptureKeyboardContext::*;
    use StandardShortcut::*;

    #[test]
    fn only_supported_contextual_actions_are_exposed() {
        assert_eq!(standard_shortcut(Selecting, 'a', false), Some(SelectAll));
        assert_eq!(standard_shortcut(Normal, 'a', false), Some(SelectAll));
        assert_eq!(standard_shortcut(Normal, 'C', false), Some(Copy));
        assert_eq!(standard_shortcut(Ocr, 'c', false), Some(Copy));
        assert_eq!(standard_shortcut(Normal, 's', false), Some(Save));
        assert_eq!(standard_shortcut(Normal, 'S', true), Some(Save));
        for context in [Selecting, Normal, Ocr, Blocked] {
            for c in ['x', 'v', 'e', 'r', 't', 'u', 'z', 'y'] {
                assert_eq!(standard_shortcut(context, c, false), None);
                assert_eq!(standard_shortcut(context, c, true), None);
            }
            assert_eq!(standard_shortcut(context, 'c', true), None);
            assert_eq!(standard_shortcut(context, 'a', true), None);
        }
        for context in [Selecting, Ocr, Blocked] {
            assert_eq!(standard_shortcut(context, 's', false), None);
            assert_eq!(standard_shortcut(context, 's', true), None);
        }
        assert_eq!(standard_shortcut(Selecting, 'c', false), None);
        assert_eq!(standard_shortcut(Ocr, 'a', false), None);
        assert_eq!(standard_shortcut(Blocked, 'a', false), None);
        assert_eq!(standard_shortcut(Blocked, 'c', false), None);
    }
}
