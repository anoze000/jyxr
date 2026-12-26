"""Offline slot copy. Plan by default. Never replace or remove a file or touch a profile."""
import argparse,hashlib,json,os,re,stat
from pathlib import Path

def ordinary(p):
    if p.is_symlink() or p.is_junction() or (p.exists() and
        getattr(p.stat(),'st_file_attributes',0)&stat.FILE_ATTRIBUTE_REPARSE_POINT):
        raise ValueError(f'不可用的链接或挂载点：{p}')
    if p.exists() and p.is_file() and p.stat().st_nlink!=1:
        raise ValueError(f'非独立文件：{p}')
    return p

def folder(p):
    p=Path(p).absolute()
    for q in (p,*p.parents):
        ordinary(q)
        if q.exists() and not q.is_dir(): raise NotADirectoryError(q)
    if p.resolve()!=p:raise ValueError(p)
    return p

def digest(p):
    if not ordinary(p).exists():return None
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()

def plan(source,target,games=None):
    src,dst=folder(source),folder(target)
    if not src.is_dir():raise NotADirectoryError(src)
    if (dst!=src and (dst.is_relative_to(src) or src.is_relative_to(dst))):
        raise ValueError('目录不能嵌套')
    if not games:
        games=['.']+[p.name for p in sorted(src.iterdir()) if ordinary(p).is_dir() and (p/'saves').is_dir()]
    if len({g.lower() for g in games})!=len(games):raise ValueError('重复主包')
    rows=[]
    for name in games:
        if name!='.' and (not re.fullmatch(r'[A-Za-z0-9_-][A-Za-z0-9_.-]{0,79}',name) or
                          name.endswith('.') or os.path.isreserved(name)):
            raise ValueError(name)
        left=folder(src/name/'saves')
        right=folder(dst/name/'saves')
        for key in [*(f'save-slot-{n}.json' for n in range(1,31)),'quicksave.json','autosave.json']:
            old=digest(left/key)
            new=digest(right/key)
            action='缺失' if old is None else '已同' if new==old else '冲突' if new is not None else '待新建'
            rows.append(dict(game=name,file=key,source=old,target=new,status=action))
    return dict(source=str(src),target=str(dst),games=games,rows=rows)

def stamp(doc):
    return hashlib.sha256(json.dumps(doc,sort_keys=True,ensure_ascii=False).encode()).hexdigest()

def run(source,target,games=None,confirm=None):
    doc=plan(source,target,games)
    doc['digest']=stamp(doc)
    if not confirm:return doc
    if doc['digest']!=confirm:raise ValueError('清单已变，请重新预览')
    for row in doc['rows']:
        if row['status']!='待新建':continue
        try:
            sub=Path(row['game'])/'saves'
            src=folder(Path(doc['source'])/sub)/row['file']
            dst=folder(Path(doc['target'])/sub)
            data=ordinary(src).read_bytes()
            if hashlib.sha256(data).hexdigest()!=row['source']:raise ValueError('源档已变')
            dst.mkdir(parents=True,exist_ok=True)
            path=ordinary(folder(dst)/row['file'])
            with path.open('xb') as out:out.write(data)
            if digest(path)!=row['source']:raise ValueError('写入核对未通过')
            row['status']='已新建'
        except (OSError,ValueError) as exc:
            row['status']='失败'
            row['error']=str(exc)
    return doc

if __name__=='__main__':
    arg=argparse.ArgumentParser(description=__doc__)
    arg.add_argument('source')
    arg.add_argument('target')
    arg.add_argument('--game',action='append')
    arg.add_argument('--confirm')
    opt=arg.parse_args()
    report=run(opt.source,opt.target,opt.game,opt.confirm)
    print(json.dumps(report,ensure_ascii=False,indent=2))
    if any(row['status'] in ['冲突','失败'] for row in report['rows']):raise SystemExit(2)
