"""Render a mapped local site with WebKitGTK. Communicate only over the host's pipes."""
import base64
import io
import json
import mimetypes
import sys
from pathlib import Path
from urllib.parse import urlsplit, unquote

import gi
gi.require_version("Gtk", "3.0")
gi.require_version("WebKit2", "4.1")
from gi.repository import Gio, GLib, Gtk, WebKit2

config = json.loads(sys.stdin.readline())
root = Path(config["root"]).resolve(strict=True)
url = urlsplit(config["url"])
context = WebKit2.WebContext.new_ephemeral()


def serve(request):
    target = urlsplit(request.get_uri())
    path = (root / unquote(target.path).lstrip("/")).resolve()
    if path.is_dir():
        path = (path / "index.html").resolve()
    if target.hostname != url.hostname or not path.is_relative_to(root) or not path.is_file():
        request.finish_error(GLib.Error("Missing local resource"))
        return
    content = path.read_bytes()
    stream = Gio.MemoryInputStream.new_from_bytes(GLib.Bytes.new(content))
    mime = mimetypes.guess_type(str(path))[0] or "application/octet-stream"
    request.finish(stream, len(content), mime)


context.register_uri_scheme("knx-preview", serve)
security = context.get_security_manager()
security.register_uri_scheme_as_secure("knx-preview")
security.register_uri_scheme_as_cors_enabled("knx-preview")
view = WebKit2.WebView.new_with_context(context)
manager = view.get_user_content_manager()
manager.register_script_message_handler("host")
manager.connect("script-message-received::host",
                lambda _, event: print("message", event.get_js_value().to_json(0)))
bridge = """window.chrome = {webview: Object.assign(new EventTarget(), {
    postMessage(data) { window.webkit.messageHandlers.host.postMessage(data) }
})}"""
for script in [bridge] + config["scripts"]:
    manager.add_script(WebKit2.UserScript.new(script, WebKit2.UserContentInjectedFrames.TOP_FRAME,
                                              WebKit2.UserScriptInjectionTime.START, None, None))
window = Gtk.Window()
window.set_default_size(1100, 780)
window.add(view)
window.show_all()


def receive(fd, condition):
    line = sys.stdin.readline()
    if not line:
        Gtk.main_quit()
        return False
    value = json.dumps(json.loads(line))
    js = "window.chrome.webview.dispatchEvent(new MessageEvent('message',{data:" + value + "}))"
    view.evaluate_javascript(js, -1, None, None, None, None, None)
    return True


def captured(browser, result, *_):
    try:
        png = io.BytesIO()
        browser.get_snapshot_finish(result).write_to_png(png)
        print("image", base64.b64encode(png.getvalue()).decode("ascii"))
    except Exception as error:
        print("error", str(error).splitlines()[0])


def capture():
    if not view.is_loading():
        view.get_snapshot(WebKit2.SnapshotRegion.VISIBLE, WebKit2.SnapshotOptions.NONE, None, captured, None)
    return True


GLib.io_add_watch(sys.stdin, GLib.IO_IN | GLib.IO_HUP, receive)
GLib.timeout_add(450, capture)
view.load_uri(url._replace(scheme="knx-preview").geturl())
Gtk.main()
