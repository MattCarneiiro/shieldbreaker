import sys, math
from fontTools.ttLib import TTFont
from fontTools import subset
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.basePen import BasePen
from fontTools.pens.ttGlyphPen import TTGlyphPen
src,out,k,name=sys.argv[1],sys.argv[2],float(sys.argv[3]),sys.argv[4]
o=subset.Options(); o.layout_features=['kern']; o.notdef_outline=True; o.name_IDs=[]
f=TTFont(src); s=subset.Subsetter(o)
s.populate(unicodes=list(range(0x20,0x7f))+list(range(0xa0,0x180))+[0x2010,0x2011,0x2013,0x2014,0x2018,0x2019,0x201c,0x201d,0x2022,0x2026,0x2212,0x203a,0x2039,0x20ac,0x2192,0x2190,0x2191,0x2193])
s.subset(f)
gs=f.getGlyphSet(); upm=f['head'].unitsPerEm
class Facet(BasePen):
    def __init__(self,gs,p): super().__init__(gs); self.p=p
    def _moveTo(self,a): self.p.moveTo(a)
    def _lineTo(self,a): self.p.lineTo(a)
    def _closePath(self): self.p.closePath()
    def _curveToOne(self,b,c,d):
        a=self._getCurrentPoint()
        chord=math.dist(a,d)
        # A small curve is a corner. A shallow one is almost a line. Both become one facet.
        dev=max(abs((d[0]-a[0])*(a[1]-q[1])-(a[0]-q[0])*(d[1]-a[1]))/(chord or 1) for q in (b,c))
        if chord>upm*.045 and dev>upm*.018:
            self.p.lineTo((a[0]+(b[0]-a[0])*k,a[1]+(b[1]-a[1])*k))
            self.p.lineTo((d[0]+(c[0]-d[0])*k,d[1]+(c[1]-d[1])*k))
        self.p.lineTo(d)
glyphs={}; metrics={}
for g in f.getGlyphOrder():
    p=TTGlyphPen(None); gs[g].draw(Facet(gs,p)); gl=p.glyph()
    gl.coordinates.toInt() if hasattr(gl,'coordinates') else None
    glyphs[g]=gl; metrics[g]=f['hmtx'][g][0]
fb=FontBuilder(upm,isTTF=True); fb.setupGlyphOrder(f.getGlyphOrder()); fb.setupCharacterMap(f.getBestCmap())
fb.setupGlyf(glyphs)
gt=fb.font['glyf']
fb.setupHorizontalMetrics({g:(w,getattr(gt[g],'xMin',0) or 0) for g,w in metrics.items()})
h=f['hhea']; fb.setupHorizontalHeader(ascent=h.ascent,descent=h.descent)
lic="This Font Software is licensed under the SIL Open Font License, Version 1.1. This license is available with a FAQ at: https://openfontlicense.org"
fb.setupNameTable(dict(copyright="Copyright 2020 The Inter Project Authors. Faceted outlines: Copyright 2026 The ShieldBreaker Authors",familyName=name,styleName="Regular",uniqueFontIdentifier=name+" 1.0",fullName=name,psName=name.replace(' ','')+"-Regular",version="Version 1.000",licenseDescription=lic,licenseInfoURL="https://openfontlicense.org"))
os2=f['OS/2']; fb.setupOS2(sTypoAscender=h.ascent,sTypoDescender=h.descent,sTypoLineGap=0,usWinAscent=max(h.ascent,int(fb.font['head'].yMax)),usWinDescent=max(-h.descent,-int(fb.font['head'].yMin)),usWeightClass=600,sxHeight=os2.sxHeight,sCapHeight=os2.sCapHeight,fsSelection=0x40)
fb.setupPost()
if 'GPOS' in f: fb.font['GPOS']=f['GPOS']
fb.save(out)
import os; print(out,os.path.getsize(out),len(glyphs))
