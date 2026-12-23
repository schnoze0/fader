"""Extract the pinned KoeAI LLVC-HFG tensors. Never execute pickle instructions."""
import hashlib, math, pickletools, struct, sys, zipfile
from pathlib import Path
# https://huggingface.co/KoeAI/llvc_models/resolve/ebfe8c0fdeb974a7eeb463b3abbc8ce42a0e3851/models/checkpoints/llvc_hfg/G_500000.pth
source=Path(sys.argv[1])
if hashlib.sha256(source.read_bytes()).hexdigest()!='ca046f9a77b36ebfe473923503c5a69260af67f8a1dac317483f2e00ae28e4ed':
    raise ValueError('Unexpected checkpoint')
z=zipfile.ZipFile(source)
ops=[(op.name,v) for op,v,_ in pickletools.genops(z.read('G_500000/data.pkl')) if op.name not in ('BINPUT','LONG_BINPUT')]
buf=bytearray(b'HFG1')
for i,(op,key) in enumerate(ops):
    if op=='SETITEMS': break
    if op!='BINUNICODE' or '.' not in key: continue
    j=next(t for t in range(i,i+20) if ops[t][0]=='BINPERSID')
    idx=ops[j-4][1]
    assert idx.isnumeric() and ops[j+1][1]==0
    dims=[]
    for kind,val in ops[j+2:]:
        if kind.startswith('TUPLE'): break
        dims.append(val)
    raw=z.read('G_500000/data/'+idx)
    assert len(raw)==4*math.prod(dims)
    print(key,dims)
    buf+=struct.pack('<II',len(key),len(raw))+key.encode('ascii')+raw
Path(sys.argv[2]).write_bytes(buf)
print(len(buf),hashlib.sha256(buf).hexdigest())
