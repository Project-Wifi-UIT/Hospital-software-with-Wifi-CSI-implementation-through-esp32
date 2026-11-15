# Kiem tra noi dung va pham vi dong ma trong bao cao da tao.
# Day la kiem tra bao cao, khong thay the build hoac kiem thu ung dung.
from pathlib import Path
import json
from docx import Document
import sys
sys.stdout.reconfigure(encoding='utf-8')
root=Path(__file__).resolve().parents[2]
blocks=json.loads((root/'reports/_work/coverage.json').read_text(encoding='utf8'))
groups={}
for b in blocks:groups.setdefault(b['file'],[]).append(b)
assert len([f for f in groups if f.endswith('.cs')])==13
for f,bs in groups.items():
    lines=(root/f).read_text(encoding='utf-8-sig').splitlines()
    assert bs[0]['start']==1 and bs[-1]['end']==len(lines)
    assert all(a['end']+1==b['start'] for a,b in zip(bs,bs[1:]))
    print(f, len(lines), len(bs))
doc=Document(root/'reports/BaoCao_GiaiThichCode_WinForms_PostgreSQL.docx')
text='\n'.join(p.text for p in doc.paragraphs)
for b in blocks:
    lines=(root/b['file']).read_text(encoding='utf-8-sig').splitlines()
    for i in range(b['start'],b['end']+1):
        assert f'{i:03d}  {lines[i-1]}' in text, (b['file'],i)
assert text.count('Password=<read from protected configuration>')==1
for f in ['HospitalUsers/Forms/MainForm.cs','HospitalUsers/Forms/RegisterForm.cs','reports/001-schema.postgresql.sql']:
    print('\nFILE',f)
    for i,line in enumerate((root/f).read_text(encoding='utf-8-sig').splitlines(),1):
        print(f'{i:03d} {line}')
print('Every source line is included and explained by a contiguous block.')
