"""Static checks only. Run at the repo root after publishing a Windows ZIP."""
import hashlib
import json
import struct
import sys
import zipfile
from pathlib import Path

with zipfile.ZipFile(sys.argv[1]) as bundle:
    names = bundle.namelist()
    assert len({x.casefold() for x in names}) == len(names)
    print('Windows ZIP entries', len(names), 'longest relative path', len(max(names, key=len)))
    runtime = json.loads(bundle.read('tools/ios/runtime.json'))
    assert runtime['rid'] == 'win-x64'
    for name, digest in runtime['hashes'].items():
        assert hashlib.sha256(bundle.read('tools/ios/' + name)).hexdigest() == digest
        print('runtime hash OK', name)
    for name in ('QueenBee.Desktop.exe', 'QueenBee.Agent.exe', 'QueenBee.Runtime.Worker.exe',
                 'nx.exe', 'coreclr.dll', 'e_sqlite3.dll', 'libSkiaSharp.dll', 'tools/ios/node.exe'):
        data = bundle.read(name)
        offset = struct.unpack_from('<I', data, 60)[0]
        assert struct.unpack_from('<IH', data, offset) == (0x4550, 0x8664)
        print('PE x64', name)
    for directory in ['PageFlow', 'DeviceInfo', 'Replays']:
        for path in Path('samples', directory).glob('*'):
            if path.is_file() and not path.name.startswith('.'):
                assert bundle.read(path.as_posix()) == path.read_bytes()
                print('matches source', path)
    print('STATIC_ONLY')
