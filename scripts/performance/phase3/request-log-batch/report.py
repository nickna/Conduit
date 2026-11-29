from collections import defaultdict,Counter
from itertools import permutations
from pathlib import Path
import json,sys

def read(p):return json.loads(p.read_bytes())
def main(folder,mode):
    cfg=read(folder/'configuration.json');summary=read(folder/'summary.json');q=read(folder/'qualification-state.json');manifest=read(folder/'measure/manifest.json')
    assert cfg['profile']=='core' and not cfg.get('diagnosticBudgets') and cfg['interleavedControl'] and q['baselineRevision']=='10d9190d52d764a547841c696e4daa8edaca4b61' and q['candidateRevision']=='5da774d93389e77c3a653d46719324be52a835b1'
    assert len(manifest)==len(summary['runs'])==18 and summary['collectionValidated'] and summary['allWorkloadsPassed'] and q['primaryCollectionValidated']
    assert len(q['financial'])==3 and all(f['fullyReconciled'] and f['financialInvariantsPassed'] and f['recordedSpendConservationPassed'] for f in q['financial'])
    orders=[tuple(r['cohort'] for r in manifest if r['run']==h) for h in range(1,7)];assert set(orders)==set(permutations(('fixed','legacy','candidate')))
    windows=[];signature={}
    for r in manifest:
        role=r['cohort'];n=r['run'];case=r['caseId'];base=folder/'measure';raw=read(base/(case+'.stdout.log'));warm=read(base/(case+'-warm.stdout.log'))
        assert r['case']=='responses-json' and r['passed'] and r['requests']==1000 and r['warmups']==100 and raw['passed'] and warm['passed']
        wires={};
        for data,size in [(raw,1000),(warm,100)]:
            rs=data['measured']['requests'];assert len(rs)==size and data['configuration']['concurrency']==4
            for a in rs:
                assert a['status']==200 and a['validated'] and a['provider']['completed'] and a['bytesRead']>0
                wires[a['id']]=tuple(a[k] for k in ('status','bytesRead','events','contentChunks','usageEvents','toolArgumentFragments'))+(a['provider']['bytesFlushed'],)
        assert len(wires)==1100
        if n in signature:assert signature[n]==wires
        else:signature[n]=wires
        trace=base/(r['providerInstanceId']+'-gateway-ef25.tsv')
        if mode!='observed':assert not trace.exists();continue
        lines=[s.split('\t') for s in trace.read_text().splitlines()];header=lines[0];assert header[0]=='v1' and header[3]=='1000' and header[4]=='0' and header[5]==header[6] and header[7:]==['0','0','0']
        saves={row[1]:row for row in lines if row[0]=='save'};commands=defaultdict(list)
        for row in lines:
            if row[0]=='insert':commands[row[1]].append(row)
        assert set(commands)==set(saves) and sum(int(s[9]) for s in saves.values())==1100
        details=[]
        for k,s in saves.items():
            batch=commands[k];counts=[int(c[10]) for c in batch];assert s[10]=='Completed' and all(c[11]=='Executed' for c in batch) and sum(counts)==int(s[9])
            tids=set(c[12] for c in batch)
            if role=='candidate' and len(batch)>1:assert max(counts)<=25 and len(tids)==1 and '' not in tids and all(c[13]=='True' for c in batch)
            details.append({'request':s[5],'rows':int(s[9]),'saveTicks':[s[3],s[4]],'sqlStatementCounts':counts,'transactionIds':sorted(tids),'backendPids':sorted({int(c[9]) for c in batch})})
        assert any(s['rows']==100 and (s['sqlStatementCounts']==[25]*4 if role=='candidate' else s['sqlStatementCounts']==[100]) for s in details)
        windows.append({'arm':role,'history':n,'saves':details})
    metrics={c['baseline']+'->'+c['candidate']:c['metrics'] for c in summary['comparisons']};assert len(metrics)==4
    result={'orders':orders,'windows':windows,'metrics':metrics,'verifiedMeasuredAndWarmupWireRows':19800,'financial':q['financial'],'placement':cfg['cpuPlacement']}
    (folder.parent/'focused-report.json').write_text(json.dumps(result,indent=2)+'\n')
    for pair,ms in metrics.items():print(mode,pair,[(k,ms[k]['status'],ms[k]['medianPairedRatio']) for k in ('p99Milliseconds','serverWindowCpuMillisecondsPerValidated','validatedRatePerSecond')])
if __name__=='__main__':main(Path(sys.argv[1]),sys.argv[2])
