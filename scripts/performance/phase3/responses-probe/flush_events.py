from collections import defaultdict
def rows(path,pid,hz):
    lines=[l.split("\t") for l in path.read_text().splitlines()]
    ver,proc,freq,tracked,live,started,completed,pending,running,errors=lines[0]
    assert ver=="v1" and int(proc)==pid and int(freq)==hz and int(tracked)==1000
    assert int(live)==int(pending)==int(running)==int(errors)==0 and int(started)==int(completed)
    saves={};inserts={};per_save=defaultdict(list)
    for record in lines[1:]:
        typ,parent,unique,a,b,owner,active,end_owner,end_active,*extra=record
        a,b=int(a),int(b)
        assert a<b and active in ("True","False") and end_active in ("True","False")
        item=dict(id=unique,start=a,end=b,owner=owner,active=active=="True",endOwner=end_owner,endActive=end_active=="True")
        if typ=="save":
            count,result=extra;assert result=="Completed" and parent not in saves and int(count)>0
            item.update(id=parent,context=unique,rows=int(count));saves[parent]=item
        else:
            assert typ=="insert";backend,count,result=extra
            assert result=="Executed" and int(backend)>0 and int(count)>0 and unique not in inserts
            item.update(backend=int(backend),statements=int(count));inserts[unique]=item;per_save[parent].append(item)
    assert saves and set(saves)==set(per_save)
    for k,s in saves.items():
        qs=sorted(per_save[k],key=lambda q:q["start"])
        assert all(s["start"]<=q["start"]<q["end"]<=s["end"] for q in qs)
        assert all(a["end"]<=b["start"] for a,b in zip(qs,qs[1:]))
        assert all(q["owner"]==q["endOwner"]==s["owner"]==s["endOwner"] for q in qs)
        assert all(q["active"]==q["endActive"]==s["active"]==s["endActive"] for q in qs)
        s["insertStatements"]=sum(q["statements"] for q in qs)
        s["insertDurationTicks"]=sum(q["end"]-q["start"] for q in qs)
        s["saveStartToFirstInsertTicks"]=qs[0]["start"]-s["start"]
        s["lastInsertEndToSaveEndTicks"]=s["end"]-qs[-1]["end"]
        s["betweenInsertTicks"]=sum(b["start"]-a["end"] for a,b in zip(qs,qs[1:]))
        assert sum(s[k] for k in ("insertDurationTicks","saveStartToFirstInsertTicks","lastInsertEndToSaveEndTicks","betweenInsertTicks"))==s["end"]-s["start"]
        s["commands"]=len(qs);s["backends"]=sorted({q["backend"] for q in qs})
    return {"saveEvents":int(started),"logSaves":len(saves),"insertCommands":len(inserts),
            "entitiesSaved":sum(s["rows"] for s in saves.values()),"insertStatements":sum(q["statements"] for q in inserts.values())},list(saves.values())
