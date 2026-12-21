"""Entrypoint for the isolated, owned Windows interpreter (-I -B)."""
import os
from pathlib import Path
import sys


def main():
    if not sys.flags.isolated or not sys.dont_write_bytecode or len(sys.argv) != 3:
        return 2
    name, research_root = sys.argv[1:]
    if not Path(research_root).is_absolute() or not Path(research_root).is_dir():
        return 2
    # Keep the research tree off sys.path. Verify pinned sources lazily on start.
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    from protocol import Pipe, Session
    from research_sources import ResearchSources
    session = Session(Pipe(name), ResearchSources(Path(research_root)))
    sys.addaudithook(session.before_bind)
    session.run()
    return 0


if __name__ == "__main__":
    try:
        status = main()
    except Exception:
        status = 2
    os._exit(status)
