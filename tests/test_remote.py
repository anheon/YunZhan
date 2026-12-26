"""Offline only. No subprocess, network, real /etc or /opt writes."""
import unittest,tempfile,os,sys,hashlib,io,json,contextlib,types
from pathlib import Path
from unittest.mock import patch
ROOT_DIR=Path(__file__).resolve().parent.parent
class Remote(unittest.TestCase):
    def setUp(self):
        scratch=ROOT_DIR/'build'/'scratch'
        scratch.mkdir(parents=True,exist_ok=True)
        self.t=tempfile.TemporaryDirectory(dir=scratch)
        self.addCleanup(self.t.cleanup)
        self.d=Path(self.t.name)
        self.req=dict(id='a'*32,port=39184,act='install',key='1'*64)
        self.req['proof']=hashlib.sha256(self.req['key'].encode()).hexdigest()
        self.req['pin']=''
        src=(ROOT_DIR/'src'/'remote.py').read_text(encoding='utf8')
        src=src.replace('import os, sys, stat, time, json, re, ipaddress, platform, shutil, hashlib, subprocess, tempfile, signal, fcntl','import os,sys,time,json,re,ipaddress,platform,shutil,hashlib,subprocess,tempfile,signal')
        src=src.replace('os.umask(0o077)','').replace('os.environ.update(PATH=', '# disabled: os.environ.update(PATH=')
        src=src.replace('__REQUEST_JSON__',repr(self.req)).replace("dir='/opt'","dir=SCRATCH")
        src=src.replace("Path('/run/lock/yunzhan-hy2.lock')","TESTLOCK")
        lock=types.SimpleNamespace(exists=lambda:False,open=lambda mode:io.StringIO())
        flags=types.SimpleNamespace(LOCK_EX=2,LOCK_NB=4,flock=lambda *a:None)
        self.m={'__name__':'test','SCRATCH':str(self.d),'io':io,'TESTLOCK':lock,'fcntl':flags}
        exec(compile(src,'fixture','exec'),self.m)
        self.original=self.m.copy()
        self.m.update(ROOT=self.d/'managed',UNIT=self.d/'unit',oscheck=lambda readonly=False:('x86_64',444,4000),
            clean_host=lambda *a:'filter',active=False,healthy=lambda data:self.healthy,call=self.fake,
            out=lambda *a:'inactive' if '--property=ActiveState' in a else '',udp=lambda p:'',isup=lambda:False,certificate=lambda:'a'*64)
        self.m['PACKAGES']['x86_64']=('amd64',hashlib.sha256(b'MOCK').hexdigest())
        self.healthy=True
        self.calls=[]
        self.env=patch.dict(os.environ,{'SSH_CONNECTION':'8.8.4.4 12000 1.2.3.4 22'})
        self.env.start()
        self.addCleanup(self.env.stop)
        self.sp=patch('subprocess.run',side_effect=self.untar)
        self.sp.start()
        self.addCleanup(self.sp.stop)
        self.oldclean=src[src.index('def clean_host'):src.index('def unit_text')]
    def fake(self,*args,**kw):
        self.calls.append(args[0])
        if args[0]=='curl':Path(args[args.index('-o')+1]).write_bytes(b'MOCK')
        if args[0]=='openssl':
            Path(args[args.index('-keyout')+1]).write_text('PRIVATE')
            Path(args[args.index('-out')+1]).write_text('PUBLIC')
        state='ActiveState=inactive\nUnitFileState=disabled\nLoadState=loaded\n' if 'show' in args else ''
        return types.SimpleNamespace(returncode=1 if 'is-enabled' in args else 0,stdout=state.encode())
    def untar(self,args,stdout,**kw):
        assert args[0]=='tar'
        stdout.write(b'FAKE')
        return types.SimpleNamespace(returncode=0)
    def runstep(self,act):
        self.req['act']=act
        if act in ('repair','remove') and not self.req.get('pin'):self.req['pin']='a'*64
        capture=io.StringIO()
        with contextlib.redirect_stdout(capture):self.m['main'](self.req)
        if self.req['key']:self.assertNotIn(self.req['key'],capture.getvalue())
        self.assertNotIn(self.req['proof'],capture.getvalue())
        return capture.getvalue()
    def prepare_reclaim(self):
        self.runstep('install')
        self.calls.clear()
        self.m.update(reclaim_paths=lambda:None,stable_state=lambda svc:'active')
    def test_reclaim_readonly_and_status(self):
        import base64
        self.prepare_reclaim()
        root=self.m['ROOT']
        before={p:p.read_bytes() for p in root.iterdir()}
        for state,peer,ok,result in [('active','8.8.4.4',True,'ready'),('active','8.8.8.8',True,'source'),
                                    ('inactive','8.8.4.4',False,'stopped'),('active','8.8.4.4',False,'attention')]:
            self.m['stable_state']=lambda svc:state
            self.healthy=ok
            capture=io.StringIO()
            with contextlib.redirect_stdout(capture):self.m['reclaim'](peer)
            line=capture.getvalue().strip()
            self.assertTrue(line.startswith('YZ1|node|'))
            self.assertNotIn(self.req['key'],line)
            record=json.loads(base64.b64decode(line.split('|')[2]))
            self.assertEqual((record['Deployment'],record['Secret'],record['Status']),(self.req['id'],self.req['key'],result))
        self.assertEqual(before,{p:p.read_bytes() for p in root.iterdir()})
        self.assertEqual(self.calls,[])
    def test_reclaim_invalid_request(self):
        for fields in [dict(kind='wg'),dict(kind='vless'),dict(kind='hy2',source='arbitrary'),dict(kind='hy2',port=1234)]:
            with self.assertRaises(self.m['Failure']):self.m['valid'](dict(fields,act='reclaim'))
    def test_reclaim_rejects_drift(self):
        self.prepare_reclaim()
        path=self.m['ROOT']/'owner.json'
        meta=json.loads(path.read_bytes())
        for change in [dict(files=None),dict(check='0'*64),dict(port=3333),dict(id='0'*32)]:
            path.write_text(json.dumps(dict(meta,**change)))
            with self.assertRaises(self.m['Failure']):self.m['reclaim']('8.8.4.4')
        path.write_text(json.dumps(meta))
        (self.m['ROOT']/'config.json').write_text('{}')
        with self.assertRaises(self.m['Failure']):self.m['reclaim']('8.8.4.4')
    def test_reclaim_modified_templates(self):
        self.prepare_reclaim()
        root=self.m['ROOT']
        path=root/'owner.json'
        meta=json.loads(path.read_bytes())
        unit=self.m['UNIT']
        original=unit.read_bytes()
        unit.write_bytes(original+b'# custom')
        path.write_text(json.dumps(dict(meta,unit=self.m['sha'](unit.read_bytes()))))
        with self.assertRaises(self.m['Failure']):self.m['reclaim']('8.8.4.4')
        unit.write_bytes(original)
        cfg=json.loads((root/'config.json').read_bytes())
        cfg['inbounds'][0]['users'].append(dict(name='other',password='test'))
        (root/'config.json').write_text(json.dumps(cfg))
        path.write_text(json.dumps(dict(meta,files=self.m['inventory'](root))))
        with self.assertRaises(self.m['Failure']):self.m['reclaim']('8.8.4.4')
    def test_change_credentials_and_recover_lost_reply(self):
        self.runstep('install')
        self.req.update(newPort=44550,newKey='e'*64,newProof=self.m['sha'](b'e'*64))
        self.assertIn('YZ1|ready|',self.runstep('repair'))
        cfg=json.loads((self.m['ROOT']/'config.json').read_text())
        self.assertEqual(cfg['inbounds'][0]['listen_port'],44550)
        self.assertEqual(cfg['inbounds'][0]['users'][0]['password'],'e'*64)
        self.assertIn('YZ1|revision|updated',self.runstep('check'))
    def test_change_port_busy_untouched(self):
        self.runstep('install')
        self.req.update(newPort=44551)
        before=(self.m['ROOT']/'owner.json').read_bytes()
        self.m['out']=lambda *a:'busy'
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertEqual(before,(self.m['ROOT']/'owner.json').read_bytes())
    def test_supervision_unknown_unit_denied(self):
        for name in ('ssh','wg-quick@wg0','../jp-hy2','yunzhan-hy2'):
            with self.assertRaises(self.m['Failure']):
                self.m['standalone'](dict(source=name,operation='adopt'),'8.8.4.4','x86_64')
        self.assertEqual(self.calls,[])
    def test_supervision_templates(self):
        import base64
        for key in ('jp-hy2','jp-ss-download'):
            kind,net,unit,_=self.m['STANDALONE'][key]
            fw='insert rule inet filter input meta nfproto ipv4 '+net+' dport 39184'
            self.m['STANDALONE'][key]=(kind,net,unit,self.m['sha'](fw.replace('meta nfproto ipv4','@SRC@').replace('39184','@PORT@').encode()))
            entry=dict(listen_port=39184,listen='0.0.0.0')
            if kind=='ss':entry.update(type='shadowsocks',method='2022-blake3-aes-128-gcm',network='tcp',password=base64.b64encode(b'x'*16).decode())
            else:
                self.m['node_pin']=lambda *a:'a'*64
                entry.update(type='hysteria2',tls=dict(enabled=True,certificate=['test'],key=['test']),users=[dict(password='test')])
            cfg=dict(inbounds=[entry],route=dict(rules=[]))
            parse=self.m['standalone_fields']
            fields,source,_=parse(key,cfg,fw,self.d)
            self.assertEqual((fields['Kind'],source),(kind,'dynamic'))
            with self.assertRaises(self.m['Failure']):parse(key,cfg,fw+' extra',self.d)
            cfg['inbounds'].append(entry)
            with self.assertRaises(self.m['Failure']):parse(key,cfg,fw,self.d)
    def test_supervision_rejects_wrong_listener(self):
        self.m['stable_state']=lambda s:'active'
        self.m['out']=lambda *a: {'ss':'users:(("sing-box",pid=9,fd=3))','systemctl':'10','nft':'udp dport 39184 comment "jp-hy2"'}[a[0]]
        with self.assertRaises(self.m['Failure']):self.m['standalone_state']('jp-hy2',39184,True)
    def test_dynamic_roaming(self):
        self.req['access']='dynamic'
        self.assertIn('YZ1|access|dynamic',self.runstep('install'))
        folder=self.m['ROOT']
        cfg=json.loads((folder/'config.json').read_text())
        self.assertEqual((folder/'peer').read_text(),'dynamic')
        self.assertFalse(any('source_ip_cidr' in r for r in cfg['route']['rules']))
        self.assertTrue(any(r.get('ip_is_private') for r in cfg['route']['rules']))
        self.assertTrue(cfg['inbounds'][0]['tls']['enabled'])
        self.assertEqual(cfg['inbounds'][0]['users'][0]['password'],self.req['key'])
        self.assertIn('meta nfproto ipv4 udp dport 39184 counter accept',(folder/'firewall').read_text())
        self.calls.clear()
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.8.8 12000 1.2.3.4 22'}):
            self.req['access']='fixed'  # restored older backup must discover actual mode
            self.assertIn('YZ1|access|dynamic',self.runstep('check'))
            self.assertFalse(self.calls)
            self.req['access']='dynamic'
            self.assertIn('YZ1|ready|',self.runstep('repair'))
            self.assertEqual(json.loads((folder/'config.json').read_text()),cfg)
        self.runstep('remove')
        self.assertFalse(folder.exists())
    def switch_modes(self,mode):
        self.m['clean_host']=lambda *a:mode
        self.runstep('install')
        root=self.m['ROOT']
        old={p.name:p.read_bytes() for p in root.iterdir()}
        cfg=json.loads(old['config.json'])
        self.req.update(access='dynamic',key='')
        self.assertIn('YZ1|access|dynamic',self.runstep('repair'))
        self.assertTrue(self.m['own'](self.req))
        fw=(root/'firewall').read_text()
        self.assertNotIn('ip saddr',fw)
        self.assertIn('udp dport 39184 counter accept',fw)
        self.assertNotIn('51820',fw)
        self.assertEqual('add rule ip yz_hy2 inbound' in fw,mode=='isolated')
        cfg['route']['rules'].pop(0)
        self.assertEqual(json.loads((root/'config.json').read_text()),cfg)
        self.req['access']='fixed'
        self.assertIn('YZ1|access|fixed',self.runstep('repair'))
        self.assertTrue(self.m['own'](self.req))
        for p in root.iterdir():self.assertEqual(old[p.name],p.read_bytes(),p.name)
    def test_switch_filter(self):self.switch_modes('filter')
    def test_switch_isolated(self):self.switch_modes('isolated')
    def test_repair_no_space_during_staging(self):
        self.runstep('install')
        root=self.m['ROOT']
        prior={p:p.read_bytes() for p in root.iterdir()}
        self.req.update(access='dynamic',key='')
        self.calls.clear()
        original=self.m['replace_file']
        def limited(path,content):
            if path.name=='config.json':raise OSError(28,'disk full')
            original(path,content)
        with patch.dict(self.m,replace_file=limited):
            with self.assertRaisesRegex(OSError,'disk full'):self.runstep('repair')
        self.assertNotIn('systemctl',self.calls)
        self.assertEqual(prior,{p:p.read_bytes() for p in root.iterdir()})
        self.assertFalse(list(self.d.glob('.yz-repair-*')))
        self.assertIn('YZ1|access|dynamic',self.runstep('repair'))
    def test_repair_no_writes_needed_for_rollback(self):
        self.runstep('install')
        root=self.m['ROOT']
        prior={p:p.read_bytes() for p in root.iterdir()}
        self.req.update(access='dynamic',key='')
        original=os.replace
        for target in ('config.json','peer','owner.json'):
            actions=[]
            def command(*args,**kw):
                if args[0]=='systemctl':actions.append(args[1])
                return self.fake(*args,**kw)
            def move(src,dst):
                if dst==root/target and src.parent.name!='old':raise OSError(28,'disk full')
                return original(src,dst)
            def write(path,content):
                self.assertFalse(actions,'unexpected write after stop')
                self.original['replace_file'](path,content)
            with self.subTest(target=target),patch.dict(self.m,call=command,replace_file=write,
                    stable_state=lambda s:'inactive' if actions and actions[-1]=='stop' else 'active'),patch('os.replace',move):
                with self.assertRaisesRegex(OSError,'disk full'):self.runstep('repair')
                self.assertEqual(actions[-1],'start')
                self.assertEqual(prior,{p:p.read_bytes() for p in root.iterdir()})
                self.assertIn('YZ1|access|fixed',self.runstep('check'))
                self.assertFalse(list(self.d.glob('.yz-repair-*')))
        self.assertIn('YZ1|access|dynamic',self.runstep('repair'))
    def test_repair_recovers_if_stop_or_followup_query_fails(self):
        self.runstep('install')
        self.req.update(access='dynamic',key='')
        root=self.m['ROOT']
        before={p:p.read_bytes() for p in root.iterdir()}
        for failure in ('stop','show'):
            actions=[]
            def command(*args,**kw):
                if args[0]=='systemctl':
                    actions.append(args[1])
                    if args[1]==failure:raise self.m['Failure']('stop timeout')
                return self.fake(*args,**kw)
            states=iter(['active','active']+(['timeout'] if failure=='show' else [])+['inactive'])
            def state(service):
                value=next(states)
                if value=='timeout':raise self.m['Failure']('show timeout')
                return value
            with self.subTest(failure=failure),patch.dict(self.m,call=command,stable_state=state):
                with self.assertRaisesRegex(self.m['Failure'],failure+' timeout'):self.runstep('repair')
                self.assertEqual(actions,['stop','start'])
                self.assertEqual(before,{p:p.read_bytes() for p in root.iterdir()})
                self.assertFalse(list(self.d.glob('.yz-repair-*')))
        self.assertIn('YZ1|access|dynamic',self.runstep('repair'))
    def test_repair_unknown_after_stop_retains_stage(self):
        self.runstep('install')
        actions=[]
        def command(*args,**kw):
            if args[0]=='systemctl':actions.append(args[1])
            return self.fake(*args,**kw)
        def state(service):
            if actions:raise self.m['Failure']('timeout')
            return 'active'
        with patch.dict(self.m,call=command,stable_state=state):
            with self.assertRaisesRegex(self.m['Failure'],'已保留'):self.runstep('repair')
        self.assertEqual(actions,['stop'])
        stage,=self.d.glob('.yz-repair-*')
        self.assertEqual((stage/'old'/'config.json').read_bytes(),(self.m['ROOT']/'config.json').read_bytes())
    def test_repair_final_public_key_failure_rolls_back(self):
        self.req.update(kind='wg')
        self.m.update(KIND='wg',TABLE='yz_wg',PREFIX='yz-wg-',SERVICE='yunzhan-wg.service')
        actions=[]
        key_output=b'A'*44
        def command(*args,**kw):
            if args[:2]==('openssl','pkey'):
                return types.SimpleNamespace(returncode=0,stdout=key_output)
            if args[0]=='systemctl':actions.append(args[1])
            return self.fake(*args,**kw)
        self.m.update(call=command,stable_state=lambda _: 'inactive' if actions and actions[-1]=='stop' else 'active')
        self.runstep('install')
        root=self.m['ROOT']
        before={p:p.read_bytes() for p in root.iterdir()}
        self.req.update(access='dynamic',key='',expected_public=self.m['encode_key'](b'A'*32))
        for key_output in (b'',b'B'*44):
            actions.clear()
            with self.subTest(size=len(key_output)),self.assertRaisesRegex(self.m['Failure'],'公钥'):
                self.runstep('repair')
            self.assertEqual(actions,['stop','start','stop','start'])
            self.assertEqual(before,{p:p.read_bytes() for p in root.iterdir()})
            self.assertTrue(self.m['own'](self.req))
            self.assertFalse(list(self.d.glob('.yz-repair-*')))
        key_output=b'A'*44
        reply=self.runstep('repair')
        self.assertEqual(reply.count('YZ1|public|'),1)
        self.assertIn('YZ1|access|dynamic',reply)
    def test_repair_retains_backup_if_restore_blocked(self):
        self.runstep('install')
        root=self.m['ROOT']
        old=(root/'firewall').read_bytes()
        self.req.update(access='dynamic',key='')
        original=os.replace
        def move(src,dst):
            if dst==root/'config.json' or (dst==root/'firewall' and Path(src).parent.name=='old'):
                raise OSError(28,'disk full')
            return original(src,dst)
        with patch('os.replace',move),self.assertRaisesRegex(self.m['Failure'],'已保留') as error:
            self.runstep('repair')
        stage,=self.d.glob('.yz-repair-*')
        self.assertIn(str(stage),str(error.exception))
        self.assertEqual((stage/'old'/'firewall').read_bytes(),old)
    def test_switch_rollback(self):
        for prior,target in [('fixed','dynamic'),('dynamic','fixed')]:
            self.req['access']=prior
            self.runstep('install')
            folder=self.m['ROOT']
            old={p:p.read_bytes() for p in folder.iterdir()}
            self.req['access']=target
            self.healthy=False
            with self.assertRaises(self.m['Failure']):self.runstep('repair')
            self.assertEqual(old,{p:p.read_bytes() for p in folder.iterdir()})
            self.healthy=True
            self.assertIn('YZ1|access|'+prior,self.runstep('check'))
            self.runstep('remove')
    def test_invalid_access_mode(self):
        for v in ('public','',None,1,True):
            self.req['access']=v
            with self.assertRaises(self.m['Failure']):self.runstep('install')
        self.assertFalse(self.calls)
    def test_switch_rejects_modified_firewall(self):
        self.runstep('install')
        (self.m['ROOT']/'firewall').write_bytes(b'changed')
        self.req['access']='dynamic'
        self.calls.clear()
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertFalse(self.calls)
    def read_node(self,key,kind='hy2',account=''):
        import base64
        req=dict(act='import-node',source=key,kind=kind,account=account)
        self.m['select_protocol'](req)
        self.m['TESTLOCK'].open=lambda *args:self.fail('unexpected lock')
        stream=io.StringIO()
        with contextlib.redirect_stdout(stream):self.m['main'](req)
        self.assertEqual(stream.getvalue().count('YZ1|node|'),1)
        self.assertFalse(self.calls)
        return json.loads(base64.b64decode(stream.getvalue().split('YZ1|node|')[1]))
    def test_native_import_is_explicit_and_read_only(self):
        path=self.d/'config.yaml'
        raw="listen: :443\nauth:\n  type: password\n  password: 'fake #1'\nobfs:\n  type: salamander\n  salamander:\n    password: hello\n"
        path.write_text(raw)
        self.m['NODE_SOURCES']={'hy2-yaml':str(path)}
        self.assertEqual(self.read_node('hy2-yaml'),dict(Kind='hy2',Port=443,Secret='fake #1',Pin='',Obfs='hello'))
        self.assertEqual(path.read_text(),raw)
        with self.assertRaises(self.m['Failure']):self.read_node('../config.yaml')
        with self.assertRaises(self.m['Failure']):self.read_node('hy2-yaml','wg')
        path.write_text("auth:\n  type: http\n  url: https://example.org\n")
        with self.assertRaisesRegex(self.m['Failure'],'外部认证'):self.read_node('hy2-yaml')
        path.write_text("auth:\n  type: userpass\n  userpass:\n    first: abc\n    other: def\n")
        with self.assertRaises(self.m['Failure']):self.read_node('hy2-yaml')
        self.assertEqual(self.read_node('hy2-yaml',account='first')['Secret'],'first:abc')
    def test_sing_import_returns_only_selected_client(self):
        path=self.d/'config.json'
        self.m['NODE_SOURCES']={'sing':str(path)}
        item=dict(type='anytls',listen_port=9443,tls=dict(enabled=True,key=['private-placeholder']),
                  users=[dict(name='a',password='only-this'),dict(name='b',password='not-this')])
        path.write_text(json.dumps(dict(inbounds=[item])))
        with self.assertRaises(self.m['Failure']):self.read_node('sing','anytls')
        with self.assertRaises(self.m['Failure']):self.read_node('sing','hy2')
        self.assertEqual(self.read_node('sing','anytls','a'),dict(Kind='anytls',Port=9443,Secret='only-this',Obfs='',Pin=''))
        path.write_text(json.dumps(dict(inbounds=[item,item])))
        with self.assertRaises(self.m['Failure']):self.read_node('sing','anytls','a')
    def test_import_public_certificate_pin(self):
        import base64
        cert=b'public-test-fixture'
        pem='-----BEGIN CERTIFICATE-----\n'+base64.b64encode(cert).decode()+'\n-----END CERTIFICATE-----'
        path=self.d/'config.json'
        self.m['NODE_SOURCES']={'sing':str(path)}
        node=dict(type='hysteria2',listen_port=443,tls=dict(enabled=True,certificate=[pem],key=['not-exported']),
                  users=[dict(name='a',password='test-fixture')])
        path.write_text(json.dumps(dict(inbounds=[node])))
        info=self.read_node('sing')
        self.assertEqual(info['Pin'],hashlib.sha256(cert).hexdigest())
        self.assertNotIn('not-exported',json.dumps(info))
    def test_import_vless_only_returns_public_material(self):
        import base64
        path=self.d/'config.json'
        self.m['NODE_SOURCES']={'sing':str(path)}
        private=base64.urlsafe_b64encode(b'Z'*32).decode().rstrip('=')
        user=dict(uuid='00000000-0000-0000-0000-000000000000',flow='xtls-rprx-vision')
        reality=dict(enabled=True,private_key=private,short_id=['aa'])
        tls=dict(enabled=True,server_name='example.org',reality=reality)
        path.write_text(json.dumps(dict(inbounds=[dict(type='vless',users=[user],tls=tls,listen_port=8443)])))
        self.m['public']=lambda key:'A'*43 if key==b'Z'*32 else self.fail()
        data=self.read_node('sing','vless')
        self.assertEqual(data['Sni'],'example.org')
        self.assertEqual(data['PublicKey'],'A'*43)
        self.assertNotIn(private,json.dumps(data))
    def test_import_does_not_disclose_invalid_configuration(self):
        path=self.d/'config.json';path.write_text('not-json private-placeholder')
        self.m['NODE_SOURCES']={'sing':str(path)}
        with self.assertRaises(self.m['Failure']) as err:self.read_node('sing')
        self.assertNotIn('private-placeholder',str(err.exception))
        with self.assertRaises(self.m['Failure']):self.m['node_yaml']("auth:\n  type: password\n  type: other")
    def test_guard_wireguard(self):
        self.target('wg',51820)
        exec(self.oldclean,self.m)
        self.m['out']=lambda *args:'wg0' if 'wireguard' in args else ''
        self.req['access']='dynamic'
        with self.assertRaisesRegex(self.m['Failure'],'WireGuard'):self.runstep('install')
        self.assertFalse(self.calls)
    def test_new_host_inspection_is_readonly_and_does_not_grant_install(self):
        self.m['TESTLOCK'].open=lambda *a:self.fail('inspection opened write lock')
        self.m['udp']=lambda *a:self.fail('inspection should not test a default port')
        with contextlib.redirect_stdout(io.StringIO()) as capture:
            self.m['main']({'act':'inspect','kind':'hy2'})
        self.assertEqual(capture.getvalue(),'YZ1|inventory|clear\n')
        self.assertFalse(self.calls)
        self.assertFalse(list(self.d.iterdir()))

    def test_new_host_rejects_other_protocol_orphans_and_late_changes(self):
        self.m['clean_host']=self.original['clean_host']
        self.assertIn('inventory|clear',self.runstep('inspect'))
        for path in (self.d/'yunzhan-wg',self.d/'yunzhan-anytls.service',self.d/'yunzhan-hy2'):
            path.write_text('preserve')
            self.assertIn('inventory|'+('hy2' if path.name.endswith('hy2') else 'present'),self.runstep('inspect'))
            for op in ('check','install'):
                with self.subTest(op=op,path=path.name), self.assertRaisesRegex(self.m['Failure'],'已有云栈'):
                    self.runstep(op)
            self.assertEqual(path.read_text(),'preserve')
            path.unlink()
        self.assertFalse(self.calls)

    def test_service_appears_during_download(self):
        self.m['clean_host']=self.original['clean_host']
        self.m['filter_mode']=lambda independent:'filter'
        late=self.d/'yunzhan-wg.service'
        def download(*args,**kwargs):
            if args[0]=='curl':late.write_text('existing')
            return self.fake(*args,**kwargs)
        self.m['call']=download
        self.assertIn('inventory|clear',self.runstep('inspect'))
        self.assertIn('eligible',self.runstep('check'))
        with self.assertRaisesRegex(self.m['Failure'],'已有云栈'):self.runstep('install')
        self.assertEqual(late.read_text(),'existing')
        self.assertFalse(self.m['ROOT'].exists())
        self.assertNotIn('systemctl',self.calls)

    def test_inspect_and_block_duplicate_or_orphaned_services(self):
        self.m['clean_host']=self.original['clean_host']
        for marker,value in [('list-unit-files','hysteria-server.service disabled'),
                             ('list-units','yunzhan-vless.service loaded inactive dead'),
                             ('list-units','hy2.service loaded active running'),
                             ('tables','table ip yz_wg'),
                             ('ruleset','comment "yz-anytls-123"'),
                             ('ss','udp UNCONN 0 16 0.0.0.0:443 *:* users:(("hysteria",pid=777,fd=3))')]:
            self.m['out']=lambda *args:value if marker in args else ''
            with self.subTest(marker=marker):
                self.assertIn('inventory|'+('hy2' if 'hysteria' in value or 'hy2.service' in value else 'present'),self.runstep('inspect'))
                for op in ('check','install'):
                    with self.assertRaises(self.m['ServiceConflict']):self.runstep(op)
        self.assertFalse(self.calls)
        self.assertFalse(list(self.d.iterdir()))

    def target(self,kind,port):
        self.req.update(kind=kind,port=port)
        self.m['select_protocol'](self.req)
        self.m.update(ROOT=self.d/('yunzhan-'+kind),UNIT=self.d/('yunzhan-'+kind+'.service'),
                      clean_host=self.original['clean_host'])
    def host_output(self,*args):
        if '-j' in args:return '{"nftables":[]}'
        if 'list-unit-files' in args:return 'hysteria-server.service enabled\njp-hy2.service enabled'
        if 'list-units' in args:return 'hysteria-server.service loaded active running'
        if '-Hlntup' in args:return 'udp UNCONN 0 16 0.0.0.0:443 *:* users:(("hysteria",pid=1,fd=5))'
        return ''
    def test_anytls_alongside_external_hy2(self):
        self.target('anytls',9443)
        self.m['out']=self.host_output
        self.assertIn('inventory|hy2',self.runstep('inspect'))
        self.assertIn('eligible',self.runstep('check'))
        self.assertFalse(self.calls)
        commands=[]
        def record(*args,**kwargs):
            commands.append(args)
            return self.fake(*args,**kwargs)
        self.m['call']=record
        self.assertIn('ready',self.runstep('install'))
        self.assertIn('tcp dport 9443',(self.m['ROOT']/'firewall').read_text())
        self.assertTrue(all('hysteria' not in str(cmd) and 'jp-hy2' not in str(cmd) for cmd in commands))
    def test_other_services_inform_but_do_not_claim_target(self):
        self.target('anytls',9443)
        for marker,value in [('list-units','mihomo.service loaded active running'),
                             ('list-units','sing-box.service loaded active running'),
                             ('wireguard','wg0'),
                             ('-Hlntup','tcp LISTEN 0 16 0.0.0.0:443 *:* users:(("xray",pid=777,fd=3))')]:
            self.m['out']=lambda *args:value if marker in args else ('{"nftables":[]}' if '-j' in args else '')
            with self.subTest(marker=marker):
                self.assertIn('inventory|present',self.runstep('inspect'))
                self.assertIn('eligible',self.runstep('check'))
        self.assertFalse(self.calls)
    def test_other_protocol_does_not_hide_target(self):
        for kind,unit in [('hy2','hysteria-server'),('anytls','anytls-server'),('vless','vless'),('wg','wg-quick@wg0')]:
            self.target(kind,9443)
            self.m['out']=lambda *a:'mihomo.service enabled\n'+unit+'.service disabled' if 'list-unit-files' in a else ''
            for op in ('check','install'):
                with self.subTest(kind=kind,op=op),self.assertRaisesRegex(self.m['ServiceConflict'],unit):
                    self.runstep(op)
        self.assertFalse(self.calls)
    def test_anytls_target_conflict_after_download(self):
        self.target('anytls',9443)
        def output(*args):
            if 'curl' in self.calls and 'list-units' in args:return 'anytls.service loaded active running'
            return self.host_output(*args)
        self.m['out']=output
        with self.assertRaisesRegex(self.m['ServiceConflict'],'anytls.service'):self.runstep('install')
        self.assertNotIn('systemctl',self.calls)
        self.assertFalse(self.m['ROOT'].exists())
    def test_hysteria_configuration_only_reserves_hy2(self):
        path=self.d/'config.yaml'
        path.write_text('preserve')
        self.m['CONFIG_PATHS']={'hy2':(str(path),)}
        self.m['out']=lambda *a:'{"nftables":[]}' if '-j' in a else ''
        self.target('hy2',39184)
        with self.assertRaisesRegex(self.m['Failure'],'同协议配置'):self.runstep('check')
        self.target('anytls',9443)
        self.assertIn('eligible',self.runstep('check'))
        self.assertEqual(path.read_text(),'preserve')
    def test_managed_hy2_preflight_still_requires_proof(self):
        self.second_node()
        self.target('anytls',9443)
        self.m['out']=self.host_output
        self.assertIn('eligible',self.runstep('check'))
        self.assertEqual(self.m['sibling_tables'],{'yz_hy2'})
        self.req['siblings']['hy2']='f'*64
        with self.assertRaisesRegex(self.m['Failure'],'无法核对'):self.runstep('install')
        self.assertFalse(self.calls)
    def test_busy_anytls_port_with_hy2(self):
        self.target('anytls',9443)
        self.m['udp']=self.original['udp']
        self.m['out']=lambda *args:'LISTEN' if args==('ss','-Hltn','sport','=',':9443') else self.host_output(*args)
        for op in ('check','install'):
            with self.assertRaisesRegex(self.m['Failure'],'端口'):self.runstep(op)
        self.assertFalse(self.calls)
    def test_independent_hy2_is_not_adopted_or_reused(self):
        old=self.second_node()
        self.req.pop('siblings')
        self.target('anytls',9443)
        before={p:p.read_bytes() for p in old.iterdir()}
        chain=dict(family='ip',name='inbound',table='yz_hy2',hook='input',policy='accept',prio=-10)
        def output(*args):
            if '-j' in args:return json.dumps({'nftables':[{'chain':chain}]})
            if 'list-unit-files' in args:return 'yunzhan-hy2.service enabled'
            if 'tables' in args:return 'table ip yz_hy2'
            return self.host_output(*args)
        self.m['out']=output
        self.req['port']=39184
        with self.assertRaisesRegex(self.m['Failure'],'端口'):self.runstep('check')
        self.req['port']=9443
        chain['policy']='drop'
        with self.assertRaisesRegex(self.m['Failure'],'防火墙'):self.runstep('check')
        chain['policy']='accept'
        self.assertIn('eligible',self.runstep('check'))
        self.assertIn('ready',self.runstep('install'))
        self.assertEqual(self.m['sibling_tables'],set())
        self.assertFalse((self.m['ROOT']/'sing-box').samefile(old/'sing-box'))
        self.assertEqual(before,{p:p.read_bytes() for p in old.iterdir()})
    def test_lightweight_service_inventory(self):
        calls=[]
        def query(*a,**kw):
            calls.append(a)
            value=''
            if 'list-unit-files' in a:value='ssh.service enabled\ncups.service disabled\ncustom.service static\n'
            if 'list-units' in a:value='ssh.service loaded active running SSH\ncustom.service loaded failed failed Custom\n'
            if a[0]=='ss':value='tcp LISTEN 0 128 *:22 *:* users:(("sshd",pid=124,fd=4))'
            if a[0]=='ps':value='124 2048 sshd'
            return types.SimpleNamespace(stdout=value.encode())
        self.m['call']=query
        with patch('shutil.which',return_value=None),contextlib.redirect_stdout(io.StringIO()) as capture:
            self.m['service_details']()
        text=capture.getvalue()
        for row in ['unit|ssh.service|active|enabled','unit|cups.service|inactive|disabled','unit|custom.service|failed|static',
                    'port|*:22|tcp|sshd','process|sshd|124|2','listing|ok']:
            self.assertIn(row,text)
        self.assertTrue(all(c[0] in ('systemctl','ss','ps') for c in calls))
        self.assertFalse(any('args' in str(c) for c in calls))
    def test_service_details_failure_is_partial(self):
        def fail(*a,**kw):raise self.m['Failure']('unavailable')
        self.m['call']=fail
        with patch('shutil.which',return_value=None),contextlib.redirect_stdout(io.StringIO()) as capture:
            self.m['service_details']()
        self.assertIn('listing|files,ports,process,units',capture.getvalue())
    def test_containers_use_local_endpoints(self):
        calls=[]
        def query(*a,**kw):
            calls.append(a)
            return types.SimpleNamespace(stdout=b'web|running\n' if a[0] in ('docker','podman') else b'123')
        self.m['call']=query
        with patch('shutil.which',return_value='present'),patch.object(Path,'is_socket',return_value=True),contextlib.redirect_stdout(io.StringIO()) as capture:
            self.m['service_details']()
        for name in ('docker','podman'):
            self.assertIn(name+'|web|running',capture.getvalue())
            self.assertTrue(any(c[0]==name and 'ps' in c and any(x.startswith('unix://') for x in c) for c in calls))
    def test_existing_hy2_allows_monitoring_without_host_writes(self):
        self.m['TESTLOCK'].open=lambda *a:self.fail('unexpected lock')
        self.m['manage']=lambda *a:self.fail('unexpected protocol operation')
        self.m['out']=lambda *args:'jp-hy2.service loaded active running' if 'list-units' in args else ''
        flags=[]
        def platform_check(readonly):
            flags.append(readonly)
            return ('x86_64',444,4000)
        self.m['oscheck']=platform_check
        self.m['monitor']=lambda:self.m['say']('sample','ok')
        frames=b'{"act":"inspect","kind":"hy2"}\n{"act":"stats","kind":"hy2"}\n'
        with contextlib.redirect_stdout(io.StringIO()) as output:self.m['batch'](io.BytesIO(frames))
        self.assertEqual(output.getvalue().splitlines(),['YZ1|inventory|hy2','YZ1|end|1','YZ1|sample|ok','YZ1|end|2'])
        self.assertEqual(flags,[True,True])
        self.assertFalse(self.calls)
        self.assertFalse(list(self.d.iterdir()))

    def test_inspection_does_not_trust_sibling_exclusions(self):
        self.m['sibling_tables'].add('yz_wg')
        self.m['out']=lambda *args:'yunzhan-wg.service disabled' if 'list-unit-files' in args else ''
        self.assertIn('inventory|present',self.runstep('inspect'))
        self.assertFalse(self.calls)

    def test_inspection_cannot_ignore_failed_inventory(self):
        def unavailable(*args):raise self.m['Failure']('unavailable')
        self.m['out']=unavailable
        self.assertIn('inventory|unknown',self.runstep('inspect'))
        self.m['clean_host']=self.original['clean_host']
        with self.assertRaisesRegex(self.m['Failure'],'unavailable'):self.runstep('check')
        self.assertFalse(self.calls)

    def test_readonly(self):
        self.assertIn('eligible',self.runstep('check'))
        self.assertFalse(self.calls)
        self.assertFalse(list(self.d.iterdir()))
    def test_sudo_login_context(self):
        self.m['login_context'](['8.8.8.8','44923','172.26.1.1','22'])
        self.assertEqual(os.environ['SSH_CONNECTION'],'8.8.8.8 44923 172.26.1.1 22')
        self.assertIn('eligible',self.runstep('check'))
    def test_bad_login_context(self):
        for args in [['8.8.8.8'],['8.8.8.8','70000','172.26.1.1','22'],['::1','1234','172.26.1.1','22']]:
            with self.assertRaises((ValueError,self.m['Failure'])):self.m['login_context'](args)
        self.assertFalse(self.calls)
    def test_lifecycle(self):
        self.runstep('install')
        self.assertTrue(self.m['own'](self.req))
        folder=self.m['ROOT']
        self.assertEqual(json.loads((folder/'config.json').read_text())['inbounds'][0]['type'],'hysteria2')
        self.assertIn('ready',self.runstep('check'))
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.8.8 12000 1.2.3.4 22'}):
            with self.assertRaises(self.m['Failure']):self.runstep('check')
            self.runstep('repair')
            self.assertEqual((folder/'peer').read_text(),'8.8.8.8')
        self.runstep('remove')
        self.assertFalse(folder.exists())
        self.assertFalse(self.m['UNIT'].exists())
    def test_rollback(self):
        self.healthy=False
        with self.assertRaises(self.m['Failure']):self.runstep('install')
        self.assertFalse(list(self.d.iterdir()))
    def test_bad_sha(self):
        self.m['PACKAGES']['x86_64']=('amd64','wrong')
        with self.assertRaises(self.m['Failure']):self.runstep('install')
        self.assertNotIn('systemctl',self.calls)
        self.assertFalse(list(self.d.iterdir()))
    def test_preexisting(self):
        self.m['UNIT'].write_text('Existing')
        with self.assertRaises(self.m['Failure']):self.runstep('install')
        self.assertEqual(self.m['UNIT'].read_text(),'Existing')
        self.assertEqual(self.calls,[])
    def test_foreign(self):
        self.runstep('install')
        self.req['id']='b'*32
        with self.assertRaises(self.m['Failure']):self.runstep('remove')
        self.assertTrue(self.m['UNIT'].exists())
    def test_port(self):
        exec(self.oldclean,self.m)
        self.m['udp']=lambda port:'LISTEN'
        with self.assertRaisesRegex(self.m['Failure'],'端口'):self.runstep('install')
        self.assertEqual(self.calls,[])
    def test_existing_node(self):
        exec(self.oldclean,self.m)
        self.m['out']=lambda *a:'jp-hy2.service enabled' if a[0]=='systemctl' else ''
        with self.assertRaisesRegex(self.m['Failure'],'代理'):self.runstep('install')
        self.assertFalse(self.calls)
    def test_init_failure(self):
        self.req['act']='repair'
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertFalse(self.calls)
    def test_external_config_protected(self):
        self.runstep('install')
        f=self.m['ROOT']/'config.json'
        f.write_text('{"modified": true}')
        self.calls.clear()
        with self.assertRaises(self.m['Failure']):self.runstep('remove')
        self.assertTrue(f.exists())
        self.assertFalse(self.calls)
    def test_untracked_file_keeps_service(self):
        self.runstep('install')
        extra=self.m['ROOT']/'handwritten.txt'
        extra.write_text('keep')
        self.calls.clear()
        with self.assertRaises(self.m['Failure']):self.runstep('remove')
        self.assertEqual(extra.read_text(),'keep')
        self.assertTrue(self.m['UNIT'].exists())
        self.assertFalse(self.calls)
    def test_collision_before_unit_write(self):
        save=self.m['save']
        def inject(path,*args):
            if path==self.m['UNIT']:path.write_text('foreign')
            save(path,*args)
        self.m['save']=inject
        with self.assertRaises((FileExistsError,self.m['Failure'])):self.runstep('install')
        self.assertEqual(self.m['UNIT'].read_text(),'foreign')
        self.assertNotIn('systemctl',self.calls)
    def test_repair_restores_original(self):
        self.runstep('install')
        old={f:f.read_bytes() for f in self.m['ROOT'].iterdir()}
        self.healthy=False
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.8.8 12000 1.2.3.4 22'}):
            with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertEqual(old,{f:f.read_bytes() for f in self.m['ROOT'].iterdir()})
    def test_local_port_owner(self):
        self.runstep('install')
        src=self.m['ROOT']/'peer'
        src.write_text('8.8.8.8')
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
    def test_changed_binary_protected(self):
        self.runstep('install')
        binary=self.m['ROOT']/'sing-box'
        binary.write_bytes(b'changed')
        self.calls.clear()
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertFalse(self.calls)
    def test_late_conflict(self):
        calls=[]
        def change(*args):
            calls.append(1)
            return 'filter' if len(calls)==1 else 'isolated'
        self.m['clean_host']=change
        with self.assertRaisesRegex(self.m['Failure'],'防火墙'):self.runstep('install')
        self.assertFalse(list(self.d.iterdir()))
        self.assertNotIn('systemctl',self.calls)
    def test_broken_manifest(self):
        self.runstep('install')
        (self.m['ROOT']/'owner.json').write_text('{')
        self.calls.clear()
        with self.assertRaises(ValueError):self.runstep('remove')
        self.assertFalse(self.calls)
    def test_mismatched_port(self):
        self.runstep('install');self.req['port']+=1;self.calls.clear()
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertFalse(self.calls)
    def test_disallow_private_source(self):
        with patch.dict(os.environ,{'SSH_CONNECTION':'192.168.4.1 12000 1.2.3.4 22'}):
            with self.assertRaises(self.m['Failure']):self.runstep('install')
        self.assertFalse(self.calls)
    def test_offline_peer_change(self):
        self.runstep('install')
        self.req['key']=''
        self.runstep('check');self.runstep('repair');self.runstep('remove')
        self.assertFalse(list(self.d.iterdir()))
    def test_unconfirmed_disable(self):
        self.runstep('install')
        self.m['call']=lambda *a,**kw:types.SimpleNamespace(returncode=0,stdout=b'')
        with self.assertRaisesRegex(self.m['Failure'],'开机启动'):self.runstep('remove')
        self.assertTrue(self.m['UNIT'].is_file())
    def test_invalid_install_key(self):
        self.req['key']='a'*64
        with self.assertRaises(self.m['Failure']):self.runstep('install')
        self.assertFalse(self.calls)
    def test_incompatible_firewall(self):
        self.m['out']=lambda *a:json.dumps(dict(nftables=[{'chain':dict(name='input',family='ip',hook='input',table='custom')}]))
        with self.assertRaises(self.m['Failure']):self.m['filter_mode']()
    def test_pre11_server_checked_only(self):
        self.runstep('install')
        p=self.m['ROOT']/'owner.json'
        meta=json.loads(p.read_text());del meta['files'];p.write_text(json.dumps(meta))
        self.assertIn('ready',self.runstep('check'))
        with self.assertRaisesRegex(self.m['Failure'],'没有完整的文件校验'):self.runstep('remove')
    def test_client_payloads(self):
        folder=ROOT_DIR/'build'/'test'
        if not (folder/'dummy-install.py').exists():self.skipTest('Build and run Verify.exe first')
        for act in ['check','install','repair','remove']:
            raw=(folder/('dummy-'+act+'.py')).read_bytes()
            # Python consumes bytes on stdin. Some Windows pipes emit a UTF-8 BOM.
            compile(raw,'embedded','exec')
            script=raw.decode('utf-8-sig').replace('\r\n','\n')
            for encoding in ('utf-8','utf-8-sig'):
                with self.subTest(action=act,encoding=encoding):
                    compile(script.encode(encoding),'embedded','exec')
            request=next(l for l in script.splitlines() if l.startswith('REQUEST='))
            self.assertEqual(script.replace(request,'REQUEST=__REQUEST_JSON__').strip(),(ROOT_DIR/'src'/'remote.py').read_text(encoding='utf8').strip())
            self.req=json.loads(request[8:]);self.assertEqual(act,self.req['act'])
            self.m['certificate']=lambda:'f'*64
            self.assertEqual(bool(self.req['key']), act=='install')
            self.assertEqual(self.req['pin'],'f'*64 if act in ('repair','remove') else '')
            result=dict(check='eligible',install='ready',repair='ready',remove='removed')[act]
            self.assertIn('YZ1|'+result+'|',self.runstep(act))
        self.assertFalse(list(self.d.iterdir()))
    def test_interrupted_install_with_new_peer(self):
        self.runstep('install')
        self.req.update(pending=1,key='')
        self.calls.clear()
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.8.8 12000 1.2.3.4 22'}):
            self.assertIn('YZ1|attention|'+'a'*64,self.runstep('check'))
            self.assertFalse(self.calls)
            self.assertIn('YZ1|ready|',self.runstep('repair'))
    def test_check_while_install_running(self):
        self.m['TESTLOCK'].exists=lambda:True
        def busy(*args):raise BlockingIOError()
        self.m['fcntl'].flock=busy
        with self.assertRaises(self.m['Failure']):self.runstep('check')
        self.assertFalse(self.calls)
    def test_unit_still_listed(self):
        self.req['pin']='e'*64
        self.m['out']=lambda *a:'yunzhan-hy2.service disabled enabled' if 'list-unit-files' in a else ''
        with self.assertRaises(self.m['Failure']):self.runstep('check')
    def test_rollback_even_if_progress_pipe_lost(self):
        self.healthy=False
        original=self.m['say']
        def progress(kind,text):
            if kind=='rollback':raise BrokenPipeError('lost stdout')
            original(kind,text)
        self.m['say']=progress
        with self.assertRaises((BrokenPipeError,self.m['Failure'])):self.runstep('install')
        self.assertEqual(list(self.d.iterdir()),[])
    def test_remove_on_manager_error(self):
        self.runstep('install')
        self.m['call']=lambda *a,**kw:types.SimpleNamespace(returncode=1,stdout=b'')
        with self.assertRaises(self.m['Failure']):self.runstep('remove')
        self.assertTrue(self.m['UNIT'].is_file())
    def test_repair_rejects_stale_certificate(self):
        self.runstep('install')
        self.req['pin']='b'*64
        self.calls.clear()
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertNotIn('systemctl',self.calls)
    def test_remove_rejects_stale_certificate(self):
        self.runstep('install')
        self.req['pin']='b'*64
        self.calls.clear()
        with self.assertRaises(self.m['Failure']):self.runstep('remove')
        self.assertTrue(self.m['UNIT'].exists())
    def test_stop_changes_config(self):
        self.runstep('install')
        file=self.m['ROOT']/'config.json'
        def race(*args,**kw):
            if 'disable' in args:file.write_text('new owner edit')
            return self.fake(*args,**kw)
        self.m['call']=race
        with self.assertRaises(self.m['Failure']):self.runstep('remove')
        self.assertEqual(file.read_text(),'new owner edit')
    def test_failed_stop_keeps_files(self):
        self.runstep('install')
        def cannot_stop(*args,**kw):
            if 'disable' in args:return types.SimpleNamespace(returncode=1,stdout=b'')
            return self.fake(*args,**kw)
        self.m['call']=cannot_stop
        with self.assertRaises(self.m['Failure']):self.runstep('remove')
        self.assertTrue(self.m['UNIT'].is_file())
    def test_loaded_service_blocks_reset_and_preflight(self):
        self.m['clean_host']=self.original['clean_host']
        for state in ('loaded active running','loaded activating auto-restart','loaded failed failed','loaded'):
            def out(*a):
                if 'list-units' in a:return 'yunzhan-hy2.service '+state
                if '-j' in a:return '{"nftables":[]}'
                return ''
            self.m['out']=out
            for pin,pending in [('a'*64,0),('',1),('',0)]:
                self.req.update(pin=pin,pending=pending,key='',kind='hy2')
                with self.subTest(state=state,pin=bool(pin),pending=pending):
                    with self.assertRaises(self.m['Failure']):self.runstep('check')
        self.assertFalse(self.calls)

    def test_absent_cached_unit(self):
        self.req.update(pin='a'*64,key='',kind='hy2')
        self.m['out']=lambda *a:'yunzhan-hy2.service not-found inactive dead' if 'list-units' in a else ''
        self.assertIn('YZ1|absent|',self.runstep('check'))

    def test_removal_faults_restore_and_retry(self):
        self.req['kind']='hy2'
        root,unit=self.m['ROOT'],self.m['UNIT']
        for target in [root/f for f in self.m['ASSETS']+('owner.json',)]+[root,unit]:
            with self.subTest(path=target.name):
                self.req['pin']=''
                self.runstep('install')
                prior={p:p.read_bytes() for p in list(root.iterdir())+[unit]}
                method='rmdir' if target==root else 'unlink'
                original=getattr(Path,method)
                def denied(p,*a,**kw):
                    if p==target:raise PermissionError('busy')
                    return original(p,*a,**kw)
                with patch.object(Path,method,denied):
                    with self.assertRaisesRegex(self.m['Failure'],'可重试卸载'):self.runstep('remove')
                self.assertTrue(self.m['own'](self.req))
                self.assertEqual(prior,{p:p.read_bytes() for p in prior})
                self.assertIn('YZ1|stopped|',self.runstep('check'))
                self.assertIn('YZ1|removed|',self.runstep('remove'))
                self.assertEqual(list(self.d.iterdir()),[])

    def test_removal_staging_full(self):
        self.runstep('install')
        self.calls.clear()
        with patch('shutil.copyfile',side_effect=OSError(28,'full')):
            with self.assertRaises(OSError):self.runstep('remove')
        self.assertTrue(self.m['own'](self.req))
        self.assertNotIn('systemctl',self.calls)
        self.assertFalse(list(self.d.glob('.yz-remove-*')))

    def test_removal_foreign_file_during_rollback(self):
        self.runstep('install')
        root=self.m['ROOT']
        original=Path.unlink
        def collision(p,*a,**kw):
            if p==root/'config.json':
                (root/'sing-box').write_bytes(b'foreign')
                raise PermissionError('busy')
            return original(p,*a,**kw)
        with patch.object(Path,'unlink',collision):
            with self.assertRaisesRegex(self.m['Failure'],'卸载恢复受阻') as err:self.runstep('remove')
        backup,=self.d.glob('.yz-remove-*')
        self.assertIn(str(backup),str(err.exception))
        self.assertEqual((root/'sing-box').read_bytes(),b'foreign')
        self.assertEqual((backup/'sing-box').read_bytes(),b'FAKE')

    def test_removal_shared_core_retry(self):
        other=self.second_node()
        self.runstep('install')
        before=self.m['inventory'](other)
        original=Path.unlink
        def deny(p,*a,**kw):
            if p==self.m['ROOT']/'peer':raise PermissionError('busy')
            return original(p,*a,**kw)
        with patch.object(Path,'unlink',deny):
            with self.assertRaisesRegex(self.m['Failure'],'可重试卸载'):self.runstep('remove')
        self.assertEqual(before,self.m['inventory'](other))
        self.assertTrue(self.m['own'](self.req))
        self.assertIn('YZ1|removed|',self.runstep('remove'))
        self.assertEqual(before,self.m['inventory'](other))

    def test_removal_cleanup_warning(self):
        self.runstep('install')
        import shutil
        original=shutil.rmtree
        def deny(p,*args,**kwargs):
            if Path(p).name.startswith('.yz-remove-'):raise PermissionError('busy')
            return original(p,*args,**kwargs)
        with patch('shutil.rmtree',deny):reply=self.runstep('remove')
        backup,=self.d.glob('.yz-remove-*')
        self.assertIn(str(backup),reply)
        self.assertIn('YZ1|removed|',reply)
        self.assertFalse(self.m['ROOT'].exists())

    def test_post_removal_recheck(self):
        self.runstep('install');self.runstep('remove')
        self.req['pin']='e'*64
        self.assertIn('YZ1|absent|',self.runstep('check'))
    def test_absence_not_reported_if_port_taken(self):
        self.req['pin']='e'*64
        self.m['udp']=lambda p:'held'
        with self.assertRaises(self.m['Failure']):self.runstep('check')
    def test_pending_install_port_taken(self):
        self.m['clean_host']=self.original['clean_host']
        self.m['udp']=lambda p:'held'
        self.req.update(kind='hy2',pending=1)
        with self.assertRaisesRegex(self.m['Failure'],'端口已被占用'):self.runstep('install')
        self.req['key']=''
        self.assertIn('YZ1|notinstalled|OK',self.runstep('check'))
        self.req['pending']=0
        with self.assertRaisesRegex(self.m['Failure'],'端口已被占用'):self.runstep('check')
        self.assertFalse(self.calls)
    def test_pending_install_residuals(self):
        self.req.update(kind='hy2',pending=1,key='')
        for command,output in [('nft','yz-hy2-'+self.req['id'][:12]),('nft','table ip yz_hy2'),
                               ('list-unit-files','yunzhan-hy2.service disabled'),
                               ('list-units','yunzhan-hy2.service loaded active running')]:
            with self.subTest(command=command,output=output):
                self.m['out']=lambda *a:output if command in a else ''
                with self.assertRaises(self.m['Failure']):self.runstep('check')
        self.m['out']=lambda *a:''
        self.m['ROOT'].mkdir()
        with self.assertRaises(self.m['Failure']):self.runstep('check')
    def test_pending_install_recovers_running_node(self):
        self.req.update(kind='hy2',pending=1)
        self.runstep('install')
        self.req.update(key='')
        self.m['isup']=lambda:True
        self.m['udp']=lambda port:'held'
        reply=self.runstep('check')
        self.assertIn('YZ1|ready|'+'a'*64,reply)
        self.assertNotIn('YZ1|notinstalled|',reply)
    def test_stopped_snapshot_without_pin(self):
        self.req.update(kind='hy2',access='dynamic')
        self.runstep('install')
        self.req.update(key='',pin='a'*64)
        self.runstep('stop')
        self.healthy=False
        self.calls.clear()
        self.req.update(pin='',pending=0)
        answer=self.runstep('check')
        self.assertIn('YZ1|stopped|'+'a'*64,answer)
        self.assertIn('YZ1|access|dynamic',answer)
        self.assertFalse(self.calls)
        self.req.update(pending=1)
        self.assertIn('YZ1|attention|',self.runstep('check'))
        self.req.update(pending=0)
        owner=self.m['ROOT']/'owner.json'
        meta=json.loads(owner.read_text())
        del meta['files']
        owner.write_text(json.dumps(meta))
        with self.assertRaises(self.m['Failure']):self.runstep('check')
    def test_snapshot_changed_source_and_failed_service(self):
        self.req.update(kind='hy2')
        self.runstep('install')
        self.req.update(pin='',key='',pending=0)
        root=self.m['ROOT']
        before={p:p.read_bytes() for p in root.iterdir()}
        self.calls.clear()
        self.m['isup']=lambda:True
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.8.8 12000 1.2.3.4 22'}):
            answer=self.runstep('check')
            self.assertIn('YZ1|source|changed',answer)
            self.assertIn('YZ1|attention|'+'a'*64,answer)
        self.assertIn('YZ1|ready|',self.runstep('check'))
        self.m.update(isup=lambda:False,stable_state=lambda _:'failed')
        self.healthy=False
        answer=self.runstep('check')
        self.assertIn('YZ1|attention|'+'a'*64,answer)
        self.assertNotIn('YZ1|ready|',answer)
        self.assertEqual(before,{p:p.read_bytes() for p in root.iterdir()})
        self.assertFalse(self.calls)
        self.req['proof']='b'*64
        with self.assertRaisesRegex(self.m['Failure'],'不属于'):self.runstep('check')
    def test_stopped_mode_from_server(self):
        self.req.update(kind='hy2',access='dynamic')
        self.runstep('install')
        self.req.update(key='',access='fixed',pin='a'*64)
        for act in ('stop','check'):
            reply=self.runstep(act)
            self.assertIn('YZ1|access|dynamic',reply)
            self.assertIn('YZ1|stopped|',reply)
    def test_service_still_activating(self):
        self.runstep('install')
        def fake(*args,**kw):
            p=self.fake(*args,**kw)
            if 'show' in args:p.stdout=p.stdout.replace(b'=inactive',b'=activating')
            return p
        self.m['call']=fake
        with self.assertRaises(self.m['Failure']):self.runstep('remove')
        self.assertTrue(self.m['UNIT'].exists())
    def test_repair_race(self):
        self.runstep('install')
        f=self.m['ROOT']/'peer'
        def race(*a,**kw):
            if 'stop' in a:f.write_text('manual change')
            return self.fake(*a,**kw)
        self.m['call']=race
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertEqual(f.read_text(),'manual change')
    def test_unknown_manager_state_before_repair(self):
        self.runstep('install')
        self.calls.clear()
        self.m['out']=lambda *a:''
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertFalse(self.calls)
    def test_stop_not_effective(self):
        self.runstep('install')
        self.m['out']=lambda *a:'active'
        config=self.m['ROOT']/'config.json'
        before=config.read_bytes()
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.8.8 12000 1.2.3.4 22'}):
            with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertEqual(before,config.read_bytes())
    def test_incompatible_service_states(self):
        for state in ('activating','deactivating','unknown',''):
            self.m['out']=lambda *a:state
            with self.assertRaises(self.m['Failure']):self.m['stable_state']('docker')
    def test_transient_docker(self):
        exec(self.oldclean,self.m)
        def output(*args):
            if 'list-units' in args:return 'docker.service loaded activating start Docker'
            if '--property=ActiveState' in args:return 'activating'
            return ''
        self.m['out']=output
        with self.assertRaisesRegex(self.m['Failure'],'docker'):self.runstep('install')
        self.assertFalse(self.calls)
    def test_binary_systemctl_output(self):
        self.runstep('install')
        import subprocess
        def child(args,**kw):
            self.assertEqual(args[0],'systemctl')
            self.assertIsInstance(kw['input'],bytes)
            output=b'LoadState=loaded\nActiveState=inactive\nUnitFileState=disabled\n' if 'show' in args else b''
            return subprocess.CompletedProcess(args,0,output,b'')
        self.m['call']=self.original['call']
        with patch('subprocess.run',side_effect=child):
            self.assertIn('YZ1|removed|',self.runstep('remove'))
        self.assertFalse(list(self.d.iterdir()))
    def test_repair_does_not_adopt_foreign_binary(self):
        self.runstep('install')
        folder=self.m['ROOT']
        original=(folder/'owner.json').read_bytes()
        def race(*a,**kw):
            if 'start' in a:(folder/'sing-box').write_bytes(b'CHANGED')
            return self.fake(*a,**kw)
        self.m['call']=race
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertEqual((folder/'owner.json').read_bytes(),original)
    def test_repair_rollback_preserves_late_edit(self):
        self.runstep('install')
        config=self.m['ROOT']/'config.json'
        def manual_change(data):
            config.write_bytes(b'manual edit')
            return False
        self.m['healthy']=manual_change
        with self.assertRaises(self.m['Failure']):self.runstep('repair')
        self.assertEqual(config.read_bytes(),b'manual edit')
    def health(self,pids=(42,),source='8.8.4.4',dport=39184,allow=True,drop=True,isolated=False,legacy=False,dynamic=False,proto="ipv4"):
        if dynamic:self.req["access"]="dynamic"
        self.m['clean_host']=lambda *a:'isolated' if isolated else 'filter'
        self.runstep('install')
        if legacy:
            owner=self.m['ROOT']/'owner.json'
            record=json.loads(owner.read_text())
            record.pop('files')
            owner.write_text(json.dumps(record))
        import subprocess
        tag='yz-hy2-'+self.req['id'][:12]
        rules=[]
        for verdict,include in [('accept',allow),('drop',drop)]:
            if not include:continue
            family,table,chain=('ip','yz_hy2','inbound') if isolated else ('inet','filter','input')
            exp=[dict(match=dict(left=dict(payload=dict(protocol='ip',field='saddr')),op='==' if verdict=='accept' else '!=',right=source)),
                 dict(match=dict(left=dict(payload=dict(protocol='udp',field='dport')),op='==',right=dport)),{verdict:None}]
            if dynamic:
                exp=exp[1:]
                if not isolated:exp.insert(0,dict(match=dict(left=dict(meta=dict(key='nfproto')),op='==',right=proto)))
            rules.append(dict(rule=dict(family=family,table=table,chain=chain,comment=tag,expr=exp)))
        def child(args,**kw):
            if args[0]=='ss':output=''.join('UNCONN 0 0 0.0.0.0:39184 0.0.0.0:* users:(("sing-box",pid=%d,fd=9))\n'%pid for pid in pids)
            elif args[0]=='nft':output=json.dumps(dict(nftables=rules))
            elif args[0]=='systemctl':output='42\n' if 'show' in args else ''
            else:raise AssertionError(args)
            return subprocess.CompletedProcess(args,0,output.encode(),b'')
        for key in ['isup','udp','out','healthy','call']:self.m[key]=self.original[key]
        with patch('subprocess.run',side_effect=child),patch('time.sleep'):
            return self.m['healthy'](self.req)
    def test_dynamic_filter_health(self):self.assertTrue(self.health(dynamic=True,drop=False))
    def test_dynamic_family_number(self):self.assertTrue(self.health(dynamic=True,drop=False,proto=2))
    def test_dynamic_isolated_health(self):self.assertTrue(self.health(dynamic=True,drop=False,isolated=True))
    def test_dynamic_reject_ipv6(self):self.assertFalse(self.health(dynamic=True,drop=False,proto="ipv6"))
    def test_dynamic_extra_drop(self):self.assertFalse(self.health(dynamic=True))
    def test_dynamic_wrong_port(self):self.assertFalse(self.health(dynamic=True,drop=False,dport=39185))
    def test_real_health_loop(self):self.assertTrue(self.health())
    def test_isolated_healthy(self):self.assertTrue(self.health(isolated=True,allow=False))
    def test_legacy_filter(self):self.assertTrue(self.health(drop=False,legacy=True))
    def test_wrong_pid(self):self.assertFalse(self.health(pids=(142,)))
    def test_multiple_owners(self):self.assertFalse(self.health(pids=(42,99)))
    def test_missing_drop_rule(self):self.assertFalse(self.health(drop=False))
    def test_wrong_source(self):self.assertFalse(self.health(source='8.8.4.5'))
    def test_wrong_port(self):self.assertFalse(self.health(dport=39185))
    def lifecycle(self,kind):
        net='tcp' if kind in ('vless','anytls') else 'udp'
        self.req.update(kind=kind,domain='example.org',pin='a'*64)
        self.m.update(KIND=kind,NET=net,TABLE='yz_'+kind,PREFIX='yz-'+kind+'-',REQUEST=self.req,
                      SERVICE='yunzhan-'+kind+'.service')
        original=self.fake
        def invoke(*cmd,**kw):
            if cmd[:2]==('openssl','pkey'):
                self.assertEqual(len(kw['stdin']),48)
                return types.SimpleNamespace(returncode=0,stdout=b'A'*44)
            return original(*cmd,**kw)
        self.m['call']=invoke
        with patch('socket.getaddrinfo',return_value=[(0,0,0,0,('8.8.8.8',443))]):
            reply=self.runstep('install')
        self.assertIn('YZ1|ready|',reply)
        self.assertEqual('YZ1|public|' in reply,kind in ('wg','vless'))
        root=self.m['ROOT']
        unit=self.m['UNIT'].read_text()
        self.assertIn('/opt/yunzhan-'+kind+'/',unit)
        self.assertIn('IPAccounting=yes',unit)
        fw=(root/'firewall').read_text()
        self.assertIn('yz-'+kind+'-',fw)
        self.assertIn(net+' dport ',fw)
        config=json.loads((root/'config.json').read_text())
        if kind=='wg':
            self.assertNotIn('inbounds',config)
            self.assertEqual(config['endpoints'][0]['peers'][0]['allowed_ips'],['10.89.0.2/32'])
            self.assertFalse(config['endpoints'][0]['system'])
        else:
            inbound=config['inbounds'][0]
            self.assertEqual(inbound['type'],'hysteria2' if kind=='hy2' else kind)
            if kind=='vless':
                self.assertEqual(inbound['users'][0]['flow'],'xtls-rprx-vision')
                self.assertEqual(inbound['tls']['reality']['handshake']['server'],'8.8.8.8')
            if kind=='anytls':self.assertNotIn('alpn',inbound['tls'])
        self.req.update(key='',access='dynamic')
        self.assertIn('YZ1|stopped',self.runstep('stop'))
        for action in ['start','restart','repair']:
            self.assertIn('YZ1|ready|',self.runstep(action))
        self.assertEqual((root/'peer').read_text(),'dynamic')
        self.assertIn('YZ1|removed',self.runstep('remove'))
        self.assertFalse(root.exists())
    def test_install_public_key_failure_rolls_back(self):
        for kind in ('wg','vless'):
            with self.subTest(kind=kind):
                self.req.update(kind=kind,domain='example.org',pending=1)
                self.m.update(KIND=kind,NET='tcp' if kind=='vless' else 'udp',TABLE='yz_'+kind,
                              PREFIX='yz-'+kind+'-',REQUEST=self.req,SERVICE='yunzhan-'+kind+'.service')
                actions=[]
                def cmd(*args,**kw):
                    if args[0]=='systemctl':actions.append(args[1])
                    if args[:2]==('openssl','pkey'):
                        if 'enable' in actions:raise self.m['Failure']('pkey failed')
                        return types.SimpleNamespace(returncode=0,stdout=b'B'*44)
                    return self.fake(*args,**kw)
                with patch.dict(self.m,call=cmd),patch('socket.getaddrinfo',return_value=[(0,0,0,0,('8.8.8.8',443))]):
                    with self.assertRaisesRegex(self.m['Failure'],'pkey failed'):self.runstep('install')
                self.assertIn('disable',actions)
                self.assertFalse(self.m['ROOT'].exists())
                self.assertFalse(self.m['UNIT'].exists())
    def test_v2_hy2(self):self.lifecycle('hy2')
    def test_v2_wg(self):self.lifecycle('wg')
    def test_v2_vless(self):self.lifecycle('vless')
    def test_v2_anytls(self):self.lifecycle('anytls')
    def test_v2_wrong_owner_stop(self):
        self.runstep('install')
        self.req.update(pin='b'*64,key='')
        self.calls.clear()
        with self.assertRaises(self.m['Failure']):self.runstep('stop')
        self.assertNotIn('systemctl',self.calls)
    def test_v2_sibling_filter(self):
        self.m['sibling_tables']={'yz_wg'}
        item={'family':'ip','name':'inbound','hook':'input','table':'yz_wg'}
        self.m['out']=lambda *a:json.dumps({'nftables':[{'chain':item}]})
        self.assertEqual(self.m['filter_mode'](),'isolated')
        item['table']='unmanaged'
        with self.assertRaises(self.m['Failure']):self.m['filter_mode']()
    def test_v2_vless_private_site(self):
        self.m['KIND']='vless'
        self.req['domain']='example.org'
        with patch('socket.getaddrinfo',return_value=[(0,0,0,0,('127.0.0.1',443))]):
            with self.assertRaises(self.m['Failure']):self.runstep('install')
        self.assertFalse(self.m['ROOT'].exists())
    def test_v2_undeclared_sibling(self):
        self.m['REQUEST']={'siblings':{'../bad':'x'}}
        with self.assertRaises(self.m['Failure']):self.m['siblings']()
    def upgrade_fixture(self,version='1.13.0',shared=False):
        if shared:self.second_node()
        self.runstep('install')
        self.req.update(pin='a'*64)
        self.calls.clear()
        self.restarts=[]
        def fake(*args,**kw):
            if args[:2]==('systemctl','restart'):self.restarts.append(args[2])
            return self.fake(*args,**kw)
        self.m.update(call=fake,out=lambda *a:'sing-box version '+(version if Path(a[0]).parent==self.m['ROOT'] else self.m['VERSION'])+'\nEnvironment: test')
        self.sp.stop()
        self.sp=patch('subprocess.run',side_effect=lambda *a,stdout,**kw:(stdout.write(b'NEW'),types.SimpleNamespace(returncode=0))[1])
        self.sp.start()
        self.addCleanup(self.sp.stop)
        return self.m['ROOT']
    @contextlib.contextmanager
    def deny_archive_cleanup(self):
        unlink=os.unlink
        def deny(path,*args,**kw):
            if Path(path).name=='release.tgz':raise OSError('archive cleanup failed')
            return unlink(path,*args,**kw)
        with patch('os.unlink',deny):
            yield
    def test_install_archive_cleanup_warning(self):
        with self.deny_archive_cleanup():reply=self.runstep('install')
        tmp,=self.d.glob('.yz-*')
        self.assertTrue((tmp/'release.tgz').is_file())
        self.assertIn('临时目录未能清理',reply)
        self.assertIn(str(tmp),reply)
        self.assertIn('YZ1|access|fixed',reply)
        self.assertEqual(reply.count('YZ1|ready|'),1)
        self.assertTrue(self.m['own'](self.req))
    def test_upgrade_archive_cleanup_warning(self):
        root=self.upgrade_fixture()
        with self.deny_archive_cleanup():reply=self.runstep('upgrade')
        tmp,=self.d.glob('.yz-update-*')
        self.assertIn('临时目录未能清理',reply)
        self.assertIn(str(tmp),reply)
        self.assertEqual(reply.count('YZ1|ready|'),1)
        self.assertEqual(len(self.restarts),1)
        self.assertEqual((root/'sing-box').read_bytes(),b'NEW')
        self.assertTrue(self.m['own'](self.req))
    def test_install_failure_survives_archive_cleanup_error(self):
        self.healthy=False
        buf=io.StringIO()
        with self.deny_archive_cleanup(),contextlib.redirect_stdout(buf):
            with self.assertRaisesRegex(self.m['Failure'],'节点未正常监听'):self.m['main'](self.req)
        self.assertIn('临时目录未能清理',buf.getvalue())
        self.assertNotIn('YZ1|ready|',buf.getvalue())
        self.assertFalse(self.m['UNIT'].exists())
        self.assertFalse(self.m['ROOT'].exists())
    def test_upgrade_failure_survives_archive_cleanup_error(self):
        root=self.upgrade_fixture()
        self.m['healthy']=lambda _:len(self.restarts)!=1
        with self.deny_archive_cleanup():
            with self.assertRaisesRegex(self.m['Failure'],'已核对旧内核'):self.runstep('upgrade')
        self.assertEqual(len(self.restarts),2)
        self.assertEqual((root/'sing-box').read_bytes(),b'FAKE')
        self.assertTrue(self.m['own'](self.req))
    def test_upgrade_unchanged_no_restart(self):
        self.upgrade_fixture(self.m['VERSION'])
        self.assertIn('YZ1|ready|',self.runstep('upgrade'))
        self.assertNotIn('curl',self.calls)
        self.assertFalse(self.restarts)
    def test_upgrade_no_downgrade(self):
        self.upgrade_fixture('99.0.0')
        with self.assertRaises(self.m['Failure']):self.runstep('upgrade')
        self.assertNotIn('curl',self.calls)
    def test_upgrade_requires_pin(self):
        self.upgrade_fixture()
        self.req['pin']='b'*64
        with self.assertRaises(self.m['Failure']):self.runstep('upgrade')
        self.assertNotIn('curl',self.calls)
    def test_upgrade_checksum_failure(self):
        root=self.upgrade_fixture()
        self.m['PACKAGES']['x86_64']=('amd64','f'*64)
        with self.assertRaises(self.m['Failure']):self.runstep('upgrade')
        self.assertFalse(self.restarts)
        self.assertEqual((root/'sing-box').read_bytes(),b'FAKE')
    def test_upgrade_shared(self):
        root=self.upgrade_fixture(shared=True)
        self.m['announce']=lambda:None
        before=(root/'config.json').read_bytes()
        self.assertIn('YZ1|ready|',self.runstep('upgrade'))
        self.assertEqual(self.restarts,['yunzhan-anytls.service'])
        self.assertEqual((root/'sing-box').read_bytes(),b'NEW')
        self.assertEqual((self.d/'yunzhan-hy2'/'sing-box').read_bytes(),b'FAKE')
        self.assertEqual((root/'config.json').read_bytes(),before)
        self.assertTrue(self.m['own'](self.req))
    def newer_sibling(self):
        root=self.upgrade_fixture(shared=True)
        other=self.d/'yunzhan-hy2'
        binary=other/'sing-box'
        binary.unlink()
        binary.write_bytes(b'NEW')
        owner=other/'owner.json'
        meta=json.loads(owner.read_text())
        meta['files']=self.m['inventory'](other)
        owner.write_text(json.dumps(meta))
        original=root/'owner.json'
        old=json.loads(original.read_text())
        old['archive_sha256']='e'*64
        original.write_text(json.dumps(old))
        return root,binary
    def test_upgrade_reuse_newer_sibling(self):
        root,binary=self.newer_sibling()
        self.runstep('upgrade')
        self.assertTrue((root/'sing-box').samefile(binary))
        self.assertNotIn('curl',self.calls)
    def test_shared_upgrade_interrupted_manifest(self):
        root,binary=self.newer_sibling()
        before={p.name:p.read_bytes() for p in root.iterdir()}
        sibling=self.m['inventory'](binary.parent)
        def fail(path,data):
            self.assertEqual(path,root/'owner.json')
            self.assertTrue(binary.samefile(root/'sing-box'))
            raise OSError('manifest write failed')
        self.m['replace_file']=fail
        with self.assertRaisesRegex(self.m['Failure'],'已核对旧内核'):self.runstep('upgrade')
        self.assertEqual(before,{p.name:p.read_bytes() for p in root.iterdir()})
        self.assertTrue(self.m['own'](self.req))
        self.assertEqual(self.m['inventory'](binary.parent),sibling)
        self.assertFalse((self.d/'.yunzhan-anytls-recovery').exists())
    def test_shared_upgrade_rejects_changed_sibling(self):
        root,binary=self.newer_sibling()
        def fail(path,data):
            sibling=binary.parent/'owner.json'
            meta=json.loads(sibling.read_text())
            meta['archive_sha256']='f'*64
            sibling.write_text(json.dumps(meta))
            raise OSError('concurrent edit')
        self.m['replace_file']=fail
        with self.assertRaisesRegex(self.m['Failure'],'自动恢复未完成'):self.runstep('upgrade')
        self.assertTrue((self.d/'.yunzhan-anytls-recovery'/'sing-box').exists())
        self.assertFalse(self.restarts)
    def test_upgrade_cleanup_warning(self):
        root=self.upgrade_fixture()
        recovery=self.d/'.managed-recovery'
        original=Path.unlink
        def deny(path,*args,**kw):
            if path==recovery/'restore.json':raise PermissionError('cleanup denied')
            return original(path,*args,**kw)
        with patch.object(Path,'unlink',deny):reply=self.runstep('upgrade')
        self.assertIn('YZ1|ready|',reply)
        self.assertIn('清理未完成',reply)
        self.assertIn(str(recovery),reply)
        self.assertTrue(recovery.is_dir())
        self.assertTrue(self.m['own'](self.req))
        self.assertEqual((root/'sing-box').read_bytes(),b'NEW')
        with self.assertRaisesRegex(self.m['Failure'],'恢复目录'):self.runstep('upgrade')
        self.assertEqual(len(self.restarts),1)
    def test_upgrade_rollback_cleanup_warning(self):
        root=self.upgrade_fixture()
        self.m['healthy']=lambda _:len(self.restarts)!=1
        original=Path.unlink
        def deny(path,*args,**kw):
            if path==self.d/'.managed-recovery'/'owner.json':raise PermissionError('cleanup denied')
            return original(path,*args,**kw)
        with patch.object(Path,'unlink',deny):
            with self.assertRaisesRegex(self.m['Failure'],'已核对旧内核'):self.runstep('upgrade')
        self.assertEqual((root/'sing-box').read_bytes(),b'FAKE')
        self.assertTrue(self.m['own'](self.req))
        self.assertEqual(len(self.restarts),2)
    def test_upgrade_recover(self):
        root=self.upgrade_fixture()
        before={p.name:p.read_bytes() for p in root.iterdir()}
        self.m['healthy']=lambda _:len(self.restarts)!=1
        with self.assertRaisesRegex(self.m['Failure'],'已核对旧内核'):self.runstep('upgrade')
        self.assertEqual(len(self.restarts),2)
        self.assertEqual(before,{p.name:p.read_bytes() for p in root.iterdir()})
        self.assertFalse((self.d/'.managed-recovery').exists())
    def test_upgrade_rollback_no_additional_copy(self):
        import shutil
        root=self.upgrade_fixture()
        original=shutil.copyfile
        def copy(*a,**kw):
            if self.restarts:raise OSError('no free space')
            return original(*a,**kw)
        self.m['healthy']=lambda _:len(self.restarts)!=1
        with patch('shutil.copyfile',side_effect=copy):
            with self.assertRaisesRegex(self.m['Failure'],'已核对旧内核'):self.runstep('upgrade')
        self.assertEqual((root/'sing-box').read_bytes(),b'FAKE')
        self.assertTrue(self.m['own'](self.req))
    def test_upgrade_recovery_unhealthy(self):
        root=self.upgrade_fixture()
        self.m['healthy']=lambda _:not self.restarts
        with self.assertRaisesRegex(self.m['Failure'],'自动恢复未完成'):self.runstep('upgrade')
        self.assertEqual((self.d/'.managed-recovery'/'owner.json').read_bytes(),(root/'owner.json').read_bytes())
        self.assertEqual((root/'sing-box').read_bytes(),b'FAKE')
    def test_upgrade_interrupted_manifest_write(self):
        root=self.upgrade_fixture()
        original=self.m['replace_file']
        def fail_once(path,data):
            self.m['replace_file']=original
            raise OSError()
        self.m['replace_file']=fail_once
        with self.assertRaisesRegex(self.m['Failure'],'已核对旧内核'):self.runstep('upgrade')
        self.assertEqual((root/'sing-box').read_bytes(),b'FAKE')
        self.assertTrue(self.m['own'](self.req))
    def test_changed_source_is_reported_read_only(self):
        self.runstep('install')
        current=self.m['ROOT']/'peer'
        old=current.read_bytes()
        capture=io.StringIO()
        self.m['isup']=lambda:True
        self.req.update(act='check',kind='hy2',pin='a'*64)
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.8.8 12000 1.2.3.4 22'}):
            with contextlib.redirect_stdout(capture),self.assertRaises(self.m['Failure']):
                self.m['main'](self.req)
        self.assertIn('YZ1|source|changed',capture.getvalue())
        self.assertEqual(old,current.read_bytes())
    def test_batch_requests_are_separate(self):
        seen=[]
        def run(data):
            seen.append((self.m['KIND'],self.m['NET'],self.m['SERVICE'],len(self.m['sibling_tables'])))
            self.m['sibling_tables'].add('yz_wg')
            if data['kind']=='wg':raise self.m['Failure']('fail')
        self.m['main']=run
        stream=io.BytesIO(b'{"kind":"wg"}\n{"kind":"anytls"}\n')
        capture=io.StringIO()
        with contextlib.redirect_stdout(capture):self.m['batch'](stream)
        self.assertEqual(seen,[('wg','udp','yunzhan-wg.service',0),('anytls','tcp','yunzhan-anytls.service',0)])
        self.assertEqual(capture.getvalue().splitlines(),['YZ1|error|fail','YZ1|end|1','YZ1|end|2'])
    def test_feed_reader_and_unit(self):
        compile(self.m['FEED_APP'],'reader','exec')
        unit=self.m['feed_unit'](dict(domain='feed.example.org',serial='13'))
        self.assertIn(b'DynamicUser=yes',unit)
        self.assertIn(b'privkey13.pem',unit)
        self.assertIn(b'NoNewPrivileges=yes',unit)
        for domain in ['../../etc','x.org\nExecStart=/tmp/test','localhost','feed.%i']:
            with self.assertRaises(self.m['Failure']):
                self.m['feed_unit'](dict(domain=domain,serial='1'))

    def test_feed_batch_size(self):
        seen=[]
        self.m['main']=lambda data:seen.append(data['act'])
        with contextlib.redirect_stdout(io.StringIO()):
            self.m['batch'](io.BytesIO(b'{"act":"feed","kind":"hy2","profile":"'+b'a'*32000+b'"}\n'))
        self.assertEqual(seen,['feed'])
        with self.assertRaises(self.m['Failure']):
            self.m['batch'](io.BytesIO(b'{"act":"feed","kind":"hy2","profile":"'+b'a'*262144+b'"}\n'))

    def test_feed_conflicts_and_wireguard(self):
        import base64
        self.m.update(feed_safe=lambda *a:True,feed_current=lambda owner:None)
        args=dict(operation='publish',id='e'*32,expected='f'*32,revision='a'*32,domain='feed.example.org',
                  port=10443,devices=['b'*64],profile=base64.b64encode(
                      b'mode: rule\nproxies:\n  - type: wireguard\nproxy-groups:\nrules:\n').decode())
        with self.assertRaisesRegex(self.m['Failure'],'版本'):self.m['feed_manager'](args)
        args['expected']=''
        with self.assertRaisesRegex(self.m['Failure'],'内容'):self.m['feed_manager'](args)
        args['devices']*=2
        with self.assertRaisesRegex(self.m['Failure'],'设备'):self.m['feed_manager'](args)
        self.assertFalse(self.calls)

    def feed_fixture(self):
        import base64
        cfg=dict(owner='a'*32,domain='feed.example.org',port=10443,serial='7',revision='b'*32,devices=['e'*64,'f'*64],
                 profile=base64.b64encode(b'mode: rule\nproxies:\nproxy-groups:\nrules:\n').decode())
        folder=self.d/'reader'
        folder.mkdir()
        (folder/'data').write_bytes(json.dumps(cfg).encode())
        (folder/'app.py').write_bytes(self.m['FEED_APP'].encode())
        unit=self.d/'reader.service'
        unit.write_bytes(self.m['feed_unit'](cfg))
        self.states=[]
        def invoke(*a,**kw):
            self.states.append(a[1])
        self.m.update(FEED_DIR=folder,FEED_UNIT=unit,feed_safe=lambda *a:True,
                      feed_current=lambda owner:json.loads((folder/'data').read_bytes()),
                      feed_credentials=lambda *a:self.fail('revocation requested DNS'),
                      stable_state=lambda *a:'active' if self.states[-1]=='start' else 'inactive',
                      call=invoke,feed_test=lambda *a:None,feed_reply=lambda value:value)
        args=dict(operation='devices',id=cfg['owner'],expected=cfg['revision'],revision='c'*32,domain=cfg['domain'],
                  host='192.0.2.1',port=10443,devices=['f'*64],profile='')
        return cfg,folder,unit,args

    def test_revoke_without_dns(self):
        cfg,folder,unit,args=self.feed_fixture()
        original=unit.read_bytes()
        result=self.m['feed_manager'](args)
        self.assertEqual(result['devices'],args['devices'])
        self.assertEqual(result['profile'],cfg['profile'])
        self.assertEqual(result['serial'],'7')
        self.assertEqual(unit.read_bytes(),original)
        self.assertEqual(self.states,['stop','start'])
        with self.assertRaises(self.m['Failure']):self.m['feed_manager'](args)
        self.assertEqual(self.states,['stop','start'])

    def test_revoke_tls_failure_does_not_restore_link(self):
        cfg,folder,unit,args=self.feed_fixture()
        def fail(*a):raise self.m['Failure']('TLS')
        self.m['feed_test']=fail
        self.m['feed_manager'](args)
        self.assertEqual(self.states,['stop','start','stop'])
        self.assertEqual(json.loads((folder/'data').read_bytes())['devices'],args['devices'])

    def test_revoke_all_clears_profile(self):
        cfg,folder,unit,args=self.feed_fixture()
        result=self.m['feed_manager'](dict(args,devices=[]))
        self.assertEqual((result['profile'],result['devices']),('',[]))
        self.assertEqual(self.states,['stop'])

    def test_feed_uninstall_recovers_before_retry(self):
        cfg,folder,unit,args=self.feed_fixture()
        args['operation']='remove'
        before={p:p.read_bytes() for p in [unit,*folder.iterdir()]}
        unlink=Path.unlink
        for target in before:
            def busy(p,*a,**kw):
                if p==target:raise PermissionError('busy')
                return unlink(p,*a,**kw)
            with patch.object(Path,'unlink',busy):
                with self.assertRaisesRegex(self.m['Failure'],'重试卸载'):self.m['feed_manager'](args)
            for p,content in before.items():self.assertEqual(p.read_bytes(),content)
        self.m['feed_manager'](args)
        self.assertFalse(unit.exists() or folder.exists())

    def test_revision_can_finish_after_network_change(self):
        self.req['kind']='hy2'
        self.runstep('install')
        self.req.update(newPort=44550,newKey='e'*64,newProof=self.m['sha'](b'e'*64))
        self.runstep('repair')
        self.m.update(isup=lambda:True,stable_state=lambda service:'active')
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.8.8 12345 1.2.3.4 22'}):
            value=self.runstep('check')
            self.assertIn('YZ1|revision|updated',value)
            self.assertIn('YZ1|attention|'+'a'*64,value)
            self.req['pin']='e'*64
            with self.assertRaises(self.m['Failure']):self.runstep('check')

    def test_reclaim_destination_change_explained(self):
        self.prepare_reclaim()
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.4.4 12000 1.2.3.5 22'}):
            with self.assertRaisesRegex(self.m['Failure'],'SSH 目标地址'):self.m['reclaim']('8.8.4.4')

    def standalone_fixture(self,state):
        import base64
        m=self.m
        key='jp-ss-download'
        path=self.d/'opt'/key
        path.mkdir(parents=True)
        (self.d/'root').mkdir()
        unit=self.d/'etc/systemd/system'/(key+'.service')
        unit.parent.mkdir(parents=True)
        unit.write_text('test')
        for name in ('sing-box','fw','config.json'):(path/name).write_text('{}')
        def mockpath(*a):
            if str(a[0]).startswith('/'):return self.d/str(a[0])[1:]/Path(*a[1:])
            return Path(*a)
        def listing(folder,u,k):return {f.name:m['sha'](f.read_bytes()) for f in [unit,*path.iterdir()]}
        def out(*a):
            if '--property=FragmentPath' in a:return str(unit)
            if '--property=NeedDaemonReload' in a:return 'no'
            if '--property=MainPID' in a:return '10'
            if a[0]=='ss' and self.state=='active':return 'users:(("sing-box",pid=10,fd=3))'
            if a[0]=='nft' and self.state=='active':return 'tcp dport 23456 comment "jp-ss-download"'
            return ''
        def download(dest,*a):(dest/'sing-box').write_bytes(b'new')
        self.state=state
        self.calls.clear()
        def fakecall(*a,**kw):
            if a[0]=='systemctl':
                self.calls.append(a[1])
                if a[1]=='start':self.state='active'
                if a[1]=='stop':self.state='inactive'
        import shutil
        m['shutil']=types.SimpleNamespace(copy2=shutil.copy2,disk_usage=lambda *a:types.SimpleNamespace(free=10**10))
        m['tempfile']=types.SimpleNamespace(mkdtemp=lambda prefix,dir:tempfile.mkdtemp(dir=self.d/'root',prefix=prefix),
                                            TemporaryDirectory=tempfile.TemporaryDirectory)
        m.update(Path=mockpath,standalone_files=listing,out=out,call=fakecall,stable_state=lambda *a:self.state,
                 core_version=lambda p:'1.11.0',download_core=download,standalone_fields=lambda *a:({'Port':23456},'dynamic',''))
        def run(op):
            data=dict(source=key,operation=op,seal=m['sha'](json.dumps([key,listing(path,unit,key)],sort_keys=True).encode()))
            with contextlib.redirect_stdout(io.StringIO()) as capture:m['standalone'](data,'8.8.8.8','x86_64')
            return json.loads(base64.b64decode(capture.getvalue().strip().split('|')[-1]))
        return run

    def test_restore_checks_client_reservations_and_real_ssh(self):
        check=self.m['check_restore_port']
        with patch.dict(os.environ,{'SSH_CONNECTION':'8.8.4.4 12000 1.2.3.5 2222'}):
            for ports in (None,[23457],['23457'],[True],[-1],[65536]):
                with self.assertRaises(self.m['Failure']):check(dict(reservedPorts=ports),23457)
            with self.assertRaises(self.m['Failure']):check(dict(reservedPorts=[22]),2222)
            check(dict(reservedPorts=[22,23457]),23456)

    def test_upgrade_keeps_inactive(self):
        result=self.standalone_fixture('inactive')('upgrade')
        self.assertFalse(result['Running'])
        self.assertNotIn('start',self.calls)

    def test_failed_service_check_and_restart(self):
        run=self.standalone_fixture('failed')
        self.assertTrue(run('check')['Failed'])
        self.assertEqual(self.calls,[])
        self.assertTrue(run('start')['Running'])
        self.assertEqual(self.calls,['start'])

    def test_incomplete_or_invalid_request(self):
        self.m['main']=lambda data:self.fail('bad request executed')
        for msg in [b'{"kind":"wg"}',b'{"kind":"../wg"}\n',b' '*16384+b'\n']:
            with self.assertRaises(self.m['Failure']):self.m['batch'](io.BytesIO(msg))
    def second_node(self,archive=None):
        self.m['protected_core']=lambda st:True  # NTFS has no POSIX mode/uid
        self.m.update(ROOT=self.d/'yunzhan-hy2',UNIT=self.d/'yunzhan-hy2.service')
        self.runstep('install')
        old=self.m['ROOT']
        if archive:
            path=old/'owner.json'
            obj=json.loads(path.read_text())
            obj['archive_sha256']=archive
            path.write_text(json.dumps(obj))
        self.req.update(siblings={'hy2':self.req['proof']},port=9443,kind='anytls')
        self.m['select_protocol'](self.req)
        self.m.update(ROOT=self.d/'yunzhan-anytls',UNIT=self.d/'yunzhan-anytls.service')
        self.calls.clear()
        return old
    def test_share_core_then_remove(self):
        old=self.second_node()
        self.runstep('install')
        self.assertNotIn('curl',self.calls)
        self.assertTrue((old/'sing-box').samefile(self.m['ROOT']/'sing-box'))
        self.assertFalse((old/'config.json').samefile(self.m['ROOT']/'config.json'))
        self.runstep('remove')
        self.assertEqual((old/'sing-box').read_bytes(),b'FAKE')
        self.m['inventory'](old)
    def test_other_core_needs_download(self):
        old=self.second_node('other')
        self.runstep('install')
        self.assertIn('curl',self.calls)
        self.assertFalse((old/'sing-box').samefile(self.m['ROOT']/'sing-box'))
    def test_unexpected_links_are_rejected(self):
        old=self.second_node()
        self.runstep('install')
        for name in ['sing-box','config.json']:
            link=self.d/'stray'
            os.link(old/name,link)
            with self.assertRaises(self.m['Failure']):self.m['inventory'](old)
            link.unlink()
    def test_undeclared_core_link_is_not_trusted(self):
        old=self.second_node()
        self.m['ROOT'].mkdir()
        os.link(old/'sing-box',self.m['ROOT']/'sing-box')
        with self.assertRaises(self.m['Failure']):self.m['inventory'](old)
    def test_rollback_shared_binary(self):
        old=self.second_node()
        self.healthy=False
        with self.assertRaises(self.m['Failure']):self.runstep('install')
        self.assertFalse(self.m['ROOT'].exists())
        self.assertEqual((old/'sing-box').stat().st_nlink,1)
        self.m['inventory'](old)
if __name__=='__main__':unittest.main(verbosity=2)
