"""Render the beginner guide. Requires reportlab, pypdfium2 and Windows fonts."""
from pathlib import Path
from xml.sax.saxutils import escape
import re
from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, Table, TableStyle, Preformatted, PageBreak, KeepTogether
from reportlab.lib.styles import ParagraphStyle
from reportlab.lib import colors
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
import pypdfium2 as pdfium

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'reports/HuongDan_HieuVaPhatTrienDuAn_VI.md'
DEST = ROOT / 'output/pdf/HuongDan_HieuVaPhatTrienDuAn_VI.pdf'
DEST.parent.mkdir(parents=True, exist_ok=True)
FONT = Path('C:/Windows/Fonts')
for name, file in [('Guide','arial.ttf'),('GuideBold','arialbd.ttf'),('GuideMono','consola.ttf')]:
    pdfmetrics.registerFont(TTFont(name,str(FONT/file)))
pdfmetrics.registerFontFamily('Guide', normal='Guide', bold='GuideBold', italic='Guide', boldItalic='GuideBold')
NAVY = colors.HexColor('#153653')
BLUE = colors.HexColor('#166eaa')
styles = {
 'body': ParagraphStyle('body',fontName='Guide',fontSize=10.2,leading=14.5,spaceAfter=8,textColor=NAVY),
 'title': ParagraphStyle('title',fontName='GuideBold',fontSize=24,leading=31,spaceBefore=18,spaceAfter=22,textColor=NAVY),
 'h2': ParagraphStyle('h2',fontName='GuideBold',fontSize=17,leading=23,spaceAfter=15,textColor=NAVY,keepWithNext=True),
 'h3': ParagraphStyle('h3',fontName='GuideBold',fontSize=11.8,leading=17,spaceBefore=9,spaceAfter=7,textColor=BLUE,keepWithNext=True),
 'cell': ParagraphStyle('cell',fontName='Guide',fontSize=9,leading=12.5,textColor=NAVY),
 'bullet': ParagraphStyle('bullet',fontName='Guide',fontSize=10.2,leading=14.5,leftIndent=12,firstLineIndent=-9,spaceAfter=5,textColor=NAVY),
 'code': ParagraphStyle('code',fontName='GuideMono',fontSize=8.1,leading=10.6,spaceAfter=8,textColor=NAVY),
 'quote': ParagraphStyle('quote',fontName='GuideBold',fontSize=11,leading=16,textColor=NAVY),
}

def inline(text):
    # Protect links, then escape ordinary text before adding safe markup.
    links=[]
    def link(match):
        links.append('<link href="'+escape(match[2],{'"':'&quot;'})+'" color="#166eaa">'+escape(match[1])+'</link>')
        return f'ZZLINK{len(links)-1}ZZ'
    text=re.sub(r'\[([^\]]+)\]\(([^)]+)\)',link,text)
    text=escape(text)
    text=re.sub(r'\*\*(.+?)\*\*',r'<b>\1</b>',text)
    text=re.sub(r'`([^`]+)`',r'<font color="#166eaa">\1</font>',text)
    for i,value in enumerate(links): text=text.replace(f'ZZLINK{i}ZZ',value)
    return text

story=[]
lines=SOURCE.read_text(encoding='utf-8').splitlines()
i=0
while i<len(lines):
    line=lines[i].strip()
    if not line: i+=1;continue
    if line=='<!-- page -->': story.append(PageBreak());i+=1;continue
    if line.startswith('```'):
        code=[];i+=1
        while i<len(lines) and not lines[i].startswith('```'):
            code.append(lines[i]);i+=1
        pre=Preformatted('\n'.join(code),styles['code'])
        box=Table([[pre]],colWidths=[491])
        box.setStyle(TableStyle([('BACKGROUND',(0,0),(-1,-1),colors.HexColor('#f0f5f8')),('BOX',(0,0),(-1,-1),.5,colors.HexColor('#d3e1ec')),('LEFTPADDING',(0,0),(-1,-1),10),('RIGHTPADDING',(0,0),(-1,-1),10),('TOPPADDING',(0,0),(-1,-1),9),('BOTTOMPADDING',(0,0),(-1,-1),6)]))
        story.extend([box,Spacer(1,9)]);i+=1;continue
    if line.startswith('|'):
        rows=[]
        while i<len(lines) and lines[i].strip().startswith('|'):
            cells=[x.strip() for x in lines[i].strip().strip('|').split('|')]
            if not all(re.fullmatch(r'[-: ]+',c) for c in cells):rows.append(cells)
            i+=1
        n=len(rows[0]); widths={2:[151,340],3:[114,185,192],4:[83,163,75,170]}[n]
        cells=[[Paragraph(inline('**'+v+'**' if r==0 else v),styles['cell']) for v in row] for r,row in enumerate(rows)]
        table=Table(cells,colWidths=widths,repeatRows=1,hAlign='LEFT')
        table.setStyle(TableStyle([('BACKGROUND',(0,0),(-1,0),colors.HexColor('#e5eef5')),('VALIGN',(0,0),(-1,-1),'TOP'),('LEFTPADDING',(0,0),(-1,-1),7),('RIGHTPADDING',(0,0),(-1,-1),7),('TOPPADDING',(0,0),(-1,-1),6),('BOTTOMPADDING',(0,0),(-1,-1),6),('LINEBELOW',(0,0),(-1,0),.6,colors.HexColor('#92b0c6')),('LINEBELOW',(0,1),(-1,-1),.3,colors.HexColor('#d3e1ec'))]))
        story.extend([table,Spacer(1,9)]);continue
    if line.startswith('# '):story.append(Paragraph(inline(line[2:]),styles['title']));i+=1;continue
    if line.startswith('## '):story.append(Paragraph(inline(line[3:]),styles['h2']));i+=1;continue
    if line.startswith('### '):story.append(Paragraph(inline(line[4:]),styles['h3']));i+=1;continue
    if line.startswith('> '):
        quote=Table([[Paragraph(inline(line[2:]),styles['quote'])]],colWidths=[491])
        quote.setStyle(TableStyle([('BACKGROUND',(0,0),(-1,-1),colors.HexColor('#edf6f5')),('LINEBEFORE',(0,0),(0,-1),3,colors.HexColor('#268e88')),('LEFTPADDING',(0,0),(-1,-1),12),('RIGHTPADDING',(0,0),(-1,-1),12),('TOPPADDING',(0,0),(-1,-1),10),('BOTTOMPADDING',(0,0),(-1,-1),10)]))
        story.extend([quote,Spacer(1,9)]);i+=1;continue
    bullet=line.startswith('- ') or re.match(r'^\d+\. ',line)
    story.append(Paragraph(inline('• '+line[2:] if line.startswith('- ') else line),styles['bullet' if bullet else 'body']))
    i+=1

def decorate(canvas,doc):
    canvas.setStrokeColor(colors.HexColor('#c7d8e5'));canvas.line(52,804,543,804)
    canvas.setFont('Guide',8);canvas.setFillColor(colors.HexColor('#526e84'))
    canvas.drawString(52,813,'HỌC VÀ TỰ PHÁT TRIỂN | DỰ ÁN BỆNH VIỆN')
    canvas.drawString(52,28,'Nhóm 4 sinh viên • Bản học tập 13/10/2026')
    canvas.drawRightString(543,28,str(doc.page))

SimpleDocTemplate(str(DEST),pagesize=(595.28,841.89),leftMargin=52,rightMargin=52,topMargin=55,bottomMargin=47,
    title='Hiểu và tự phát triển dự án bệnh viện',author='Nhóm dự án',subject='Hướng dẫn căn bản về kiến trúc, giả thuyết và các bước phát triển').build(story,onFirstPage=decorate,onLaterPages=decorate)
doc=pdfium.PdfDocument(str(DEST));qa=ROOT/'tmp/pdfs/learning-qa';qa.mkdir(parents=True,exist_ok=True)
for index in range(len(doc)):doc[index].render(scale=1.4).to_pil().save(qa/f'page-{index+1:02}.png')
print(DEST);print('Pages:',len(doc))
