"""Offline preflight of a normalized source manifest. Does not execute scripts or mutate content."""
from pathlib import Path
import argparse,json

def unique(pairs):
    obj={}
    for k,v in pairs:
        if k in obj:raise ValueError(f'重复属性 {k}')
        obj[k]=v
    return obj

def check(doc):
    if not isinstance(doc,dict) or set(doc)!={'definitions','references'}:
        raise ValueError('需要 definitions 与 references')
    winners={}
    trace=[]
    errors=[]
    for kind in ('definitions','references'):
        if type(doc[kind]) is not list:raise ValueError(kind)
        for i,row in enumerate(doc[kind],1):
            at=f'{kind}[{i}]'
            if not isinstance(row,dict) or not all(type(row.get(k)) is str and row[k].strip() for k in ('type','key','source')):
                raise ValueError(at+': 需要 type/key/source')
            key=(row['type'],row['key'])
            decision=dict(index=at,source=row['source'],type=key[0],key=key[1])
            trace.append(decision)
            def reject(why):
                decision['status']='拒绝'
                errors.append(dict(decision,error=why))
            if type(row.get('enabled',True)) is not bool:
                reject('启用位应为布尔值')
            elif row.get('enabled') is False:
                decision['status']='停用'
            elif kind=='definitions':
                if not isinstance(row.get('body'),dict):
                    reject('缺少正文')
                    continue
                if 'options' in row['body'] and not isinstance(row['body']['options'],list):
                    reject('选项须为数组')
                    continue
                action=row.get('policy','unique')
                prior=winners.get(key)
                if action not in ('first','unique','replace','extend'):
                    reject('未知同键裁决')
                elif prior is not None and action=='unique':
                    reject('重复定义：'+prior['source'])
                elif prior is not None and action=='first':
                    decision.update(status='保留首项',winner=prior['source'])
                elif action=='extend':
                    if prior is None or row.get('pack')!=prior.get('pack') or not row.get('pack'):
                        reject('增补必须有同包底表')
                        continue
                    added=row['body'].keys()-prior['body'].keys()
                    winners[key]=dict(prior,body=row['body']|prior['body'])
                    decision.update(status='仅补缺键',added=sorted(added),kept=sorted(row['body'].keys()-added))
                else:
                    winners[key]=row
                    decision.update(status='登记',previous=prior['source'] if prior else None)
            elif key not in winners:
                reject('未找到同类型目标')
            elif 'option' in row and (type(row['option']) is not int or
                not 1<=row['option']<=len(winners[key]['body'].get('options',[]))):
                reject('选项序号越界（从 1 起）')
            else:
                decision.update(status='命中',winner=winners[key]['source'])
    return dict(accepted=not errors,definitions=list(winners.values()),trace=trace,errors=errors)

if __name__=='__main__':
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument('manifest',type=Path)
    result=check(json.loads(cli.parse_args().manifest.read_bytes(),object_pairs_hook=unique))
    print(json.dumps(result,ensure_ascii=False,indent=2))
    if not result['accepted']:raise SystemExit(1)
