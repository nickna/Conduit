from pathlib import Path
from zipfile import ZipFile
import hashlib,json,os,shutil,subprocess,sys,time,uuid

def run(*args,**kw):return subprocess.run(args,check=True,**kw)
def cli(*args):return run(*args,capture_output=True,text=True).stdout.strip()
def digest(p):
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()

def main():
    staged,donor,out=map(Path,sys.argv[1:]);out.mkdir(exist_ok=True,parents=True)
    assert cli('uname','-m')=='aarch64' and cli('dotnet','--version')=='11.0.100'
    assert digest(donor)=='f094c965d130996f6041664241e307febabebf39f15ded18d571ace91db82c25'
    pubdir=staged/'work';bindings=json.loads((staged/'source-bindings.json').read_bytes());assert json.loads((staged/'published-input-integrity.json').read_bytes())['passed']
    def verify():assert all((pubdir/f['path']).stat().st_size==f['bytes'] and digest(pubdir/f['path'])==f['sha256'] for a in bindings for f in a['files'])
    verify();build=Path(os.environ['RUNNER_TEMP'])/'ef25-build';build.mkdir();src=Path(__file__).resolve().parent
    for name in ('BatchProof.csproj','Program.cs'):shutil.copyfile(src/name,build/name)
    run('dotnet','build','BatchProof.csproj','--nologo','-c','Release','-m:1','-nr:false','-p:UseSharedCompilation=false','-p:NuGetAudit=false','-p:ProductDir='+str(pubdir/'candidate-gateway'),cwd=build)
    dll=build/'bin/Release/net11.0/BatchProof.dll';image='postgres:16.15@sha256:f9a7b9ebf6f56201f949db745e47bc423c0f0f8294bafe991cc10bf74b029657'
    label='pr1778-ef25-'+uuid.uuid4().hex[:12];ref=None
    try:
        ref=cli('docker','run','--detach','--name',label,'--label','conduit.probe='+label,'--cpuset-cpus','2,3','--publish','127.0.0.1::5432','-e','POSTGRES_USER=phase2','-e','POSTGRES_PASSWORD=replay','-e','POSTGRES_DB=seed',image)
        info=json.loads(cli('docker','inspect',ref))[0];port=info['NetworkSettings']['Ports']['5432/tcp'][0]['HostPort']
        for i in range(160):
            if subprocess.run(['docker','exec',ref,'pg_isready','-U','phase2','-d','seed'],capture_output=True).returncode==0:break
            time.sleep(.25)
        else:raise RuntimeError('PostgreSQL startup failed')
        seed=build/'seed.sql'
        with ZipFile(donor) as zip,zip.open('phase3-gateway/candidate-database.sql') as f,seed.open('wb') as dest:shutil.copyfileobj(f,dest)
        with seed.open('rb') as f,(out/'schema-restore.log').open('wb') as log:run('docker','exec','-i',ref,'psql','-X','-U','phase2','-d','seed','-v','ON_ERROR_STOP=1',stdin=f,stdout=log,stderr=log)
        for arm in ('fixed','legacy','candidate'):
            dest=build/arm;dest.mkdir();actual=pubdir/(arm+'-gateway')
            for f in actual.iterdir():
                if f.is_file():os.link(f,dest/f.name)
            shutil.copyfile(dll,dest/dll.name)
            cli('docker','exec',ref,'createdb','-U','phase2','-T','seed',arm)
            url=f'Host=127.0.0.1;Port={port};Database={arm};Username=phase2;Password=replay'
            run('taskset','-c','0,1','dotnet','exec','--runtimeconfig',str(dest/'ConduitLLM.Gateway.runtimeconfig.json'),'--depsfile',str(dest/'ConduitLLM.Gateway.deps.json'),str(dest/dll.name),arm,str(out/(arm+'.json')),env={**os.environ,'PROOF_DB':url})
            proof=json.loads((out/(arm+'.json')).read_bytes());assert proof['matchedAllFields']==1427 and proof['shutdownRows']==127 and proof['exactlyOnceRetry'] and proof['foreignKeyRejected'] and proof['usedOriginalDataSourceInterceptorsAndRetry']
            print(arm,proof['service'],proof['matchedAllFields'],proof['operations'][-1],flush=True)
        verify();(out/'inputs.json').write_text(json.dumps({'donorSha256':digest(donor),'fundedDumpSha256':digest(seed),'probeSha256':digest(dll),'stagedManifest':digest(staged/'source-bindings.json'),'image':image,'files':sum(len(a['files']) for a in bindings)},indent=2))
    finally:
        if ref:
            d=json.loads(cli('docker','inspect',ref))[0];assert d['Id']==ref and d['Name']=='/'+label and d['Config']['Labels']['conduit.probe']==label
            cli('docker','rm','--force','--volumes',ref)
if __name__=='__main__':main()
