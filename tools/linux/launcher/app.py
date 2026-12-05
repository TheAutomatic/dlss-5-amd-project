"""Command line entry: ``python3 -m launcher [--no-browser] [--port N] [--package DIR] ...``."""
from __future__ import annotations

import argparse
import os
import select
import shutil
import signal
import subprocess
import sys
import threading
from pathlib import Path

from . import APP_NAME, desktop, updates
from .package import Package, find_package
from .server import App, make_server, url_for
from .state import State


def _run_updated_launcher(cmd, root: Path, backup: str, env: dict) -> int | None:
    reader, writer = os.pipe()
    child = None
    ready = False
    try:
        try:
            child = subprocess.Popen(
                cmd, cwd=root, pass_fds=(writer,),
                env=dict(env, OPTISCALER_NR_READY_FD=str(writer)),
            )
        finally:
            os.close(writer)
        ready = bool(select.select([reader], [], [], 30)[0]) and os.read(reader, 1) == b"1"
    except OSError as e:
        print("Cannot restart the updated launcher: %s" % e, file=sys.stderr)
    finally:
        os.close(reader)
    if ready:
        prev = {}
        if threading.current_thread() is threading.main_thread():
            def forward(signum, _frame):
                if child.poll() is None:
                    try:
                        child.send_signal(signum)
                    except ProcessLookupError:
                        pass
            for sig in (signal.SIGINT, signal.SIGTERM):
                prev[sig] = signal.signal(sig, forward)
        try:
            shutil.rmtree(root / backup, ignore_errors=True)
            return child.wait()
        finally:
            for sig, handler in prev.items():
                signal.signal(sig, handler)
    if child is not None:
        if child.poll() is None:
            child.kill()
        child.wait()
    updates.UpdateManager.restore_launcher_backup(root, backup)
    return None


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(prog="OptiScalerNR-Launcher.sh",
                                 description="%s - Linux launcher (local web UI for DLSSNR-AMD install.sh)" % APP_NAME)
    ap.add_argument("--no-browser", action="store_true", help="do not open a window; print the address instead")
    ap.add_argument("--port", type=int, default=0, help="listen on this port (default: random)")
    ap.add_argument("--package", metavar="DIR", help="package folder holding install.sh (default: next to the launcher)")
    ap.add_argument("--install-desktop", action="store_true", help="add a menu entry (.desktop) for this package and exit")
    ap.add_argument("--remove-desktop", action="store_true", help="remove the menu entry and exit")
    ap.add_argument("--version", action="store_true", help="print the version and exit")
    args = ap.parse_args(argv)

    pkg = Package(find_package(args.package))
    entry = Path(os.environ.get("OPTISCALER_NR_ENTRY") or (pkg.root / "OptiScalerNR-Launcher.sh" if pkg.root else ""))

    if args.version:
        print("%s %s (%s)" % (APP_NAME, pkg.version, pkg.arch))
        return 0
    if args.remove_desktop:
        for p in desktop.remove_desktop():
            print("removed", p)
        return 0
    if args.install_desktop:
        if not pkg.root or not entry.is_file():
            print("OptiScalerNR-Launcher.sh not found; run this from an extracted package.", file=sys.stderr)
            return 1
        path = desktop.install_desktop(entry, Path(__file__).resolve().parent / "web" / "icon.svg", pkg.version, pkg.arch)
        print("Menu entry created:", path)
        return 0

    if not pkg.ok:
        print("Warning: the package payload (install.sh, dlssnr-amd/) was not found; installing is disabled. "
              "Use --package <folder>.", file=sys.stderr)

    app = App(pkg, State(), wait_for_first_contact=args.no_browser, entry_script=entry if entry.is_file() else None)
    try:
        httpd = make_server(app, args.port)
    except OSError as e:
        print("Cannot listen on 127.0.0.1:%d: %s" % (args.port, e), file=sys.stderr)
        return 1
    url = url_for(app)
    print("%s %s (%s) - %s" % (APP_NAME, pkg.version, pkg.arch, pkg.root or "no package"), flush=True)
    print("UI: %s" % url, flush=True)

    stopping = False
    def stop(*_):
        nonlocal stopping
        if stopping:
            return
        stopping = True
        app.shutdown()
    signal.signal(signal.SIGINT, stop)
    signal.signal(signal.SIGTERM, stop)
    ready_fd = os.environ.pop("OPTISCALER_NR_READY_FD", "")
    if ready_fd:
        with os.fdopen(int(ready_fd), "wb") as ready:
            ready.write(b"1")

    threading.Thread(target=app.watchdog, name="watchdog", daemon=True).start()
    if not args.no_browser:
        used = desktop.open_ui(url)
        if used:
            print("Opened with %s. Closing the window quits the launcher." % used, flush=True)
        else:
            app.wait_for_first_contact = True
    try:
        httpd.serve_forever(poll_interval=0.5)
    finally:
        app.quit.set()
        httpd.server_close()
    if getattr(app, "restart_requested", False) and pkg.root:
        cmd = [sys.executable, "-m", "launcher", "--no-browser", "--port", str(app.port), "--package", str(pkg.root)]
        env = dict(os.environ, OPTISCALER_NR_SESSION_TOKEN=app.token, OPTISCALER_NR_PACKAGE=str(pkg.root))
        status = _run_updated_launcher(cmd, pkg.root, app.launcher_backup, env)
        if status is not None:
            return 128 - status if status < 0 else status
        print("Updated launcher did not start; restored the previous version.", file=sys.stderr)
        os.chdir(pkg.root)
        os.execve(sys.executable, cmd, env)
    return 0


if __name__ == "__main__":
    sys.exit(main())
