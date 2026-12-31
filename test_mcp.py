import json
import os
import pathlib
import subprocess
import sys
import tempfile

exe = os.path.abspath(sys.argv[1] if len(sys.argv)>1 else 'FlashMcp.exe')
with tempfile.TemporaryDirectory() as work:
    root = pathlib.Path(work) / 'projects'
    folder = root / 'пример'
    folder.mkdir(parents=True)
    (folder / 'package.json').write_text('{}')
    (folder / 'Sample.exe').touch()
    env = dict(os.environ, FLASH_MCP_HOME=os.path.join(work,'cache'))
    def index(*args):
        subprocess.run([exe,*args],env=env,check=True)
    index('--index',root)
    p = subprocess.Popen([exe],env=env,stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf-8')
    def call(method,**params):
        print(json.dumps(dict(jsonrpc='2.0',id=1,method=method,params=params)),file=p.stdin,flush=True)
        return json.loads(p.stdout.readline())['result']
    def tool(name,**args):
        r=call('tools/call',name=name,arguments=args)
        assert not r['isError'],r
        return json.loads(r['content'][0]['text'])
    try:
        call('initialize',protocolVersion='2025-11-25')
        assert len(call('tools/list')['tools'])==7
        assert tool('index_status')['entries']==3
        assert tool('search_files',directory=str(folder),query='package')['total']==1
        assert tool('search_folders',query='ПРИМЕР')['total']==1
        assert tool('find_apps',query='Sample')['total']==1
        assert tool('find_projects',query='package.json')['matchingMarkers']==1
        assert tool('recent_files',extension='json')['results']
        assert tool('file_info',path=str(folder/'package.json'))['bytes']==2
        assert call('tools/call',name='file_info',arguments={'path':exe})['isError']
        assert call('tools/call',name='delete_file',arguments={})['isError']
        (folder/'new.txt').touch()
        index('--refresh')
        assert tool('search_files',query='new.txt')['total']==1
        print('OK')
    finally:
        p.stdin.close()
        p.wait(timeout=15)
