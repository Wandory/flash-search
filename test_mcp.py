import json
import os
import pathlib
import subprocess
import sys
import tempfile

import time
def wait_for(check):
    end=time.monotonic()+10
    while not check():
        assert time.monotonic()<end, "change not reflected"
        time.sleep(0.08)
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
        wait_for(lambda: tool("index_status")["syncState"]=="watching")
        def found(name):
            return tool("search_files",query=name)["total"]
        started=time.monotonic()
        new=folder/'test-live.txt'
        new.touch()
        wait_for(lambda: found('test-live.txt')==1)
        print('create delay',round(time.monotonic()-started,2))
        new.rename(folder/'test-rename.txt')
        wait_for(lambda: found('test-rename.txt')==1 and not found('test-live.txt'))
        (folder/'test-rename.txt').unlink()
        wait_for(lambda: not found('test-rename.txt'))
        child=folder/'nested'
        child.mkdir()
        (child/'in-child.txt').touch()
        wait_for(lambda:found("in-child.txt")==1)
        child.rename(folder/'moved')
        wait_for(lambda:tool("search_files",query="in-child.txt")["results"]==[str(folder/'moved'/'in-child.txt')])
        p.stdin.close();p.wait(timeout=10)
        (folder/'package.json').unlink()
        p=subprocess.Popen([exe],env=env,stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding="utf-8")
        wait_for(lambda:tool("index_status")["syncState"]=="watching")
        assert not found("package.json") and found("in-child.txt")==1
        (folder/'new.txt').touch()
        index('--refresh')
        assert tool('search_files',query='new.txt')['total']==1
        print('OK')
    finally:
        p.stdin.close()
        p.wait(timeout=15)
