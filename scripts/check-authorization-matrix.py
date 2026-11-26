#!/usr/bin/env python3
"""Confere docs/AUTHORIZATION_MATRIX.md contra os controllers reais.

Uso (na raiz do repo API): python3 scripts/check-authorization-matrix.py
Sai com codigo 1 se houver endpoint sem documentacao, policy divergente ou endpoint documentado inexistente.
"""
import re,glob,sys
keys={}
for m in re.finditer(r'const string (\w+) = "([^"]+)"', open('InvestindoEmNegocio/Domain/Security/AppFeatureKeys.cs').read()): keys['Feature'+m[1]]='feature.'+m[2]
doc=open('docs/AUTHORIZATION_MATRIX.md').read()
docmap={}; cur=None
norm=lambda p: re.sub(r'\{(\w+)(:[^}]*)?\}',r'{\1}',p).rstrip('/').lower()
for l in doc.split('\n'):
    if l.startswith('#'): cur=None
    m=re.search(r'Protegidos por `(feature\.[^`]+)`',l)
    if m: cur=m[1]; continue
    m=re.match(r'- `(feature\.[^`]+)`\s*$',l)
    if m: cur=m[1]; continue
    m=re.match(r'\s*- `(GET|POST|PUT|PATCH|DELETE) ([^`]+)`',l)
    if m: docmap[(m[1],norm(m[2]))]=cur
missing=[];wrong=[];code={}
for f in sorted(glob.glob('InvestindoEmNegocio/Controllers/*Controller.cs')):
    s='\n'.join(l for l in open(f).read().split('\n') if not l.strip().startswith('//'))
    routes=re.findall(r'\[Route\("(api/v1[^"]*)"\)\]',s)
    if not routes: continue
    head,body=s.split('class ',1)
    m=re.search(r'Authorize\(Policy = AppAuthorizationPolicies\.(\w+)\)',head)
    clspol=m[1] if m else ('AllowAnonymous' if 'AllowAnonymous' in head else None)
    for m in re.finditer(r'((?:\s*\[[^\]]*\]\s*)+)\s*public[^\(]*\(',body):
        attrs=m[1]
        for h in re.finditer(r'\[Http(Get|Post|Put|Patch|Delete)(?:\("([^"]*)"\))?',attrs):
            verb=h[1].upper(); t=h[2] or ''
            path=norm('/'+routes[0]+('/'+t if t else ''))
            pm=re.search(r'Authorize\(Policy = AppAuthorizationPolicies\.(\w+)\)',attrs)
            pol=pm[1] if pm else ('AllowAnonymous' if 'AllowAnonymous' in attrs else clspol)
            exp=keys.get(pol,pol); code[(verb,path)]=exp
            if (verb,path) not in docmap: missing.append(f"{verb} {path}  [{exp}]")
            elif exp and exp.startswith('feature.') and docmap[(verb,path)] and docmap[(verb,path)]!=exp: wrong.append(f"{verb} {path}: código={exp} doc={docmap[(verb,path)]}")
print("ENDPOINTS código:",len(code)," doc:",len(docmap))
print("\nAUSENTES NO DOC (%d):"%len(missing)); print('\n'.join(missing))
print("\nPOLICY DIFERENTE (%d):"%len(wrong)); print('\n'.join(wrong))
extra=[k for k in docmap if k not in code]
print("\nNO DOC SEM ENDPOINT (%d):"%len(extra)); print('\n'.join(f"{a} {b}" for a,b in extra))
sys.exit(1 if (missing or wrong or extra) else 0)
