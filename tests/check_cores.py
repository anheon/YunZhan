"""Validate disposable config fixtures. No daemons, SSH or network tests."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from unittest.mock import patch
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
TEST = ROOT / 'build/test'
RELEASES = {
    'mihomo': (
        'MetaCubeX/mihomo/releases/download/v1.19.35/mihomo-windows-amd64-compatible-v1.19.35.zip',
        'ef7dd4dfd66a3c0f89325b6a69a946ca0962f5419c2e35df70d64647cde5dc6a'),
    'sing-box': (
        'SagerNet/sing-box/releases/download/v1.14.10/sing-box-1.14.10-windows-amd64.zip',
        'd7511909646e200c4e37ca518755d9c111d890eb41db7314e88c92c5f8005a77'),
}

def verified(folder, name):
    url, digest = RELEASES[name]
    archive = folder / (name + '.zip')
    subprocess.run(['curl.exe','-q','-fsSL','--retry','2','--max-time','90','--proto','=https',
                    '--proto-redir','=https','-o',archive,'https://github.com/'+url], check=True)
    if hashlib.sha256(archive.read_bytes()).hexdigest() != digest:
        raise ValueError('Unexpected digest for '+name)
    with ZipFile(archive) as z:
        member, = [v for v in z.namelist() if Path(v).name.startswith(name) and v.endswith('.exe')]
        exe = folder / (name+'.exe')
        exe.write_bytes(z.read(member))
    return exe

def fixtures(folder):
    # Only the server configuration builder is needed. Never call main().
    import ast
    source = (ROOT/'src/remote.py').read_text(encoding='utf8')
    functions = {'sha','public','need','server','source_rule','encode_key'}
    tree = ast.parse(source)
    tree.body = [n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name in functions]
    import base64, ipaddress, socket, re, uuid
    openssl = shutil.which('openssl') or r'C:\Program Files\Git\usr\bin\openssl.exe'
    def call(name,*args,stdin):
        if name!='openssl':
            raise ValueError(name)
        return subprocess.run([openssl,*args],input=stdin,check=True,capture_output=True)
    context = dict(globals(),**locals(),Failure=ValueError)
    exec(compile(tree,'server-fixture','exec'),context)
    subprocess.run([openssl,'req','-newkey','ec','-pkeyopt','ec_paramgen_curve:P-256',
                    '-x509','-nodes','-days','1','-subj','/CN=yunzhan.invalid',
                    '-keyout',folder/'key','-out',folder/'cert.pem'],check=True)
    with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.8.8 10000 1.2.3.4 22'}), \
         patch('socket.getaddrinfo',return_value=[(0,0,0,0,('8.8.4.4',443))]):
        for kind in ('hy2','wg','vless','anytls'):
            context['KIND']=kind
            cfg=context['server'](dict(domain='example.org',key='c'*64,port=28443),'8.8.8.8',
                (folder/'cert.pem').read_text(),(folder/'key').read_text())
            path=folder/(kind+'.json')
            path.write_text(json.dumps(cfg),encoding='utf8')
            yield kind,path

def run():
    with tempfile.TemporaryDirectory(dir=TEST) as temp:
        folder=Path(temp)
        if sys.argv[1:]==['--download']:
            mihomo,box=(verified(folder,k) for k in ('mihomo','sing-box'))
        elif len(sys.argv)==3:
            mihomo,box=(Path(v).resolve() for v in sys.argv[1:])
        else:
            raise SystemExit('Pass Mihomo and sing-box executable paths, or --download.')
        for kind,path in fixtures(folder):
            subprocess.run([box,'check','-c',path],cwd=folder,check=True,timeout=20)
            subprocess.run([mihomo,'-t','-d',TEST,'-f',TEST/('probe-'+kind+'.yaml')],cwd=folder,check=True,timeout=20)
            print(kind,'client and server config OK')

if __name__=='__main__':
    run()
