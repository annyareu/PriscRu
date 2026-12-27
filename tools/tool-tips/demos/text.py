"""Text: click the empty field, type, Enter commits, then drag a corner to scale frame and font."""
from common import *

WORD = "Hello!"
FONT_SIZE = 12.5
PAD = 4                        # GraphicText.PlainTextPadding
PRESS = (48, 56)               # ToolText anchors the top-left at the click
REST = (92, 116)
SCALE = 1.42
CARET_W = 1.5


def frames(word=WORD):
    sb = Storyboard()
    sb.add("open", OPEN)
    sb.add("press", 2)
    sb.add("release", 1)
    sb.add("type", 12)
    sb.add("enter", 5)
    sb.add("hold1", 4)
    sb.add("travel", 6)
    sb.add("press2", 2)
    sb.add("scale", 8)
    sb.add("release2", 2)
    sb.add("hold", 6)
    out = []

    def metrics(scale):
        f = font(FONT_SIZE * scale)
        asc, desc = f.getmetrics()
        # Nine em wrapping width is the initial explicit wrap width in ToolText.
        width = (FONT_SIZE * 9 + 2 * PAD) * scale
        height = (asc + desc) / SS + 2 * PAD * scale
        return f, (PRESS[0], PRESS[1], PRESS[0] + width, PRESS[1] + height)

    _, initial = metrics(1)
    _, final = metrics(SCALE)
    corner0, corner1 = initial[2:], final[2:]
    committed = sb.start("enter")
    for i in range(sb.total):
        name, t, k = sb.at(i)
        img, d = new_frame()
        if sb.during(i, "scale"):
            scale = lerp(1, SCALE, ease_out(t))
        else:
            scale = SCALE if i >= sb.start("release2") else 1
        f, box = metrics(scale)
        origin = (PRESS[0] + PAD * scale, PRESS[1] + PAD * scale)
        center = ((box[0] + box[2]) / 2, (box[1] + box[3]) / 2)
        if i < sb.start("type"):
            typed = ""
        elif sb.during(i, "type"):
            typed = word[:min(len(word), (k + 1) // 2)]
        else:
            typed = word
        editing = sb.start("release") <= i < committed

        pressed = False
        if i < sb.start("press"):
            pos, kind = PRESS, "text"
        elif sb.during(i, "press"):
            pos, kind, pressed = PRESS, "text", True
        elif sb.during(i, "release"):
            pos, kind = PRESS, "default"
        elif i < sb.start("travel"):
            pos, kind = travel(PRESS, REST, (i - sb.start("type") + 1) / 5, arc=3), "default"
        elif sb.during(i, "travel"):
            pos, kind = travel(REST, corner0, t), ("size27" if t >= 1 else "default")
        elif sb.during(i, "press2"):
            pos, kind, pressed = corner0, "size27", True
        elif sb.during(i, "scale"):
            pos, kind, pressed = box[2:], "size27", True
        else:
            pos, kind = corner1, "size27"

        if editing:
            # The editor's minimum draft height has room for two lines before any text is typed.
            draft = (box[0], box[1], box[2], max(box[3], box[1] + 2.3 * FONT_SIZE + 2 * PAD))
            rect(d, draft, outline=ACCENT, width=0.75)
        if editing or i >= committed:
            ink_text(img, origin, typed, font=f)
        if editing and blink(i - sb.start("release")):
            cx = origin[0] + f.getlength(typed) / SS + 0.6
            rect(d, (cx, origin[1] - 1, cx + CARET_W, box[3] - PAD + 1), fill=INK)

        if i >= committed:
            # The side-middle tracks change wrapping width; four corners scale the font and box.
            dashed_border(d, box)
            rotation_handle(d, (box[2], center[1]), center)
            for point in [(box[0], box[1]), (box[2], box[1]), (box[0], box[3]), (box[2], box[3]),
                          (box[0], center[1]), (box[2], center[1])]:
                handle_ring(d, *point)
            t_in = clamp01((i - committed) / 2)
            t_out = clamp01((i - committed - 2) / 2) if i > committed + 2 else 0.0
            mini_keycap_pop(d, "Enter", t_in, t_out)

        for beat, at in (("press", PRESS), ("release", PRESS), ("press2", corner0), ("release2", corner1)):
            if i >= sb.start(beat):
                press_pulse(d, at[0], at[1], (i - sb.start(beat)) / 4)
        cursor(img, pos[0], pos[1], kind, pressed=pressed)
        out.append(Frame(img))
    return out
