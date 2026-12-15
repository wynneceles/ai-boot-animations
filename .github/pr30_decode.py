"""没有硬件解码器的机器上，真素材能不能解出画面：本分支应当能，PR 原版应当不能。"""
import importlib.util
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "antigravity/linux/src"))
import gi  # noqa: E402

gi.require_version("Gst", "1.0")
from gi.repository import Gst  # noqa: E402

Gst.init(None)
import player  # noqa: E402

spec = importlib.util.spec_from_file_location("player_original", "/tmp/player_original.py")
original = importlib.util.module_from_spec(spec)
spec.loader.exec_module(original)


def frames(module, path, *args):
    pb = module._make_playbin("probe", *args)
    count = [0]
    sink = Gst.ElementFactory.make("fakesink", None)
    sink.set_property("sync", False)
    sink.get_static_pad("sink").add_probe(
        Gst.PadProbeType.BUFFER, lambda *_: (count.__setitem__(0, count[0] + 1), Gst.PadProbeReturn.OK)[1]
    )
    audio = Gst.ElementFactory.make("fakesink", None)
    pb.set_property("uri", path.as_uri())
    pb.set_property("video-sink", sink)
    pb.set_property("audio-sink", audio)
    pb.set_state(Gst.State.PLAYING)
    bus, notes, end = pb.get_bus(), [], time.monotonic() + 20
    while time.monotonic() < end and count[0] < 30:
        msg = bus.timed_pop(100 * Gst.MSECOND)
        if msg is None:
            continue
        if msg.type == Gst.MessageType.ERROR:
            notes.append("ERROR " + msg.parse_error()[0].message)
            break
        if hasattr(player, "_is_missing_video_decoder") and player._is_missing_video_decoder(msg):
            notes.append("missing-plugin(video)")
        if msg.type == Gst.MessageType.EOS:
            notes.append("EOS")
            break
    pb.set_state(Gst.State.NULL)
    return count[0], notes


print("GStreamer", Gst.version_string(), "h265 有硬解:", player._has_hardware_decoder(Gst.Caps.from_string("video/x-h265")))
bad = False
for name in ("intro.mp4", "loop.mp4"):
    path = ROOT / "antigravity/assets" / name
    for label, module, args, want in (
        ("本分支", player, (), True),
        ("本分支-强制软解", player, (True,), True),
        ("PR 原版", original, (), False),
    ):
        got, notes = frames(module, path, *args)
        ok = (got >= 30) == want
        bad |= not ok
        print(f"{'OK ' if ok else 'BAD'} {name} {label}: {got} 帧 {notes}")
sys.exit(bad)
