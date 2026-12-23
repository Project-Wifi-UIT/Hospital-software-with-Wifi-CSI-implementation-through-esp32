"""Resolve only pinned research modules, never recordings, package hooks or pyc files."""
from hashlib import sha256
from importlib.util import spec_from_loader
from pathlib import Path
import stat
import sys


def safe(path, directory=False):
    info = path.lstat()
    kind = stat.S_ISDIR(info.st_mode) if directory else stat.S_ISREG(info.st_mode) and info.st_nlink == 1
    if not kind or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
        raise ValueError()
    return info


def canonical(path):
    for part in (*reversed(path.parents), path):
        safe(part, True)
    if path.resolve(strict=True) != path:
        raise ValueError()
    return path


class ResearchSources:
    """One trusted root for the lifetime of this dedicated child."""
    def __init__(self, root):
        self.root = root
        self.loaded = False

    def verify(self, manifest=None):
        canonical(self.root)
        modules = {}
        if manifest is None:
            manifest = Path(__file__).with_name("sources.sha256").read_text("ascii")
        for line in manifest.splitlines():
            digest, relative = line.split()
            path = self.root / relative
            safe(path.parent, True)
            if safe(path).st_size > 1 << 20:
                raise ValueError()
            source = path.read_bytes()
            if sha256(source).hexdigest() != digest:
                raise ValueError()
            modules[relative[:-3].replace("/", ".")] = source
        if not self.loaded:
            if any(name.split(".")[0] in ("capture", "analysis", "vision_csi") for name in sys.modules):
                raise ValueError()
            self.modules = modules
            sys.meta_path.insert(0, self)
            self.loaded = True

    def find_spec(self, fullname, path=None, target=None):
        if fullname in ("analysis", "capture", "vision_csi"):
            return spec_from_loader(fullname, self, is_package=True)
        if fullname in self.modules:
            return spec_from_loader(fullname, self, is_package=False)
        if fullname.partition(".")[0] in ("analysis", "capture", "vision_csi"):
            raise ImportError()

    def create_module(self, spec):
        return None

    def exec_module(self, module):
        if module.__name__ in self.modules:
            source = self.modules[module.__name__]
            module.__file__ = str(self.root / (module.__name__.replace(".", "/") + ".py"))
            exec(compile(source, module.__name__, "exec"), module.__dict__)
