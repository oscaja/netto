# Genera fabricantes.gz con el index.json del paquete npm oui-data (BSD-2), que sale del registro público del IEEE.
# Uso: python3 fabricantes.py index.json fabricantes.gz
import json,re,gzip,collections,sys
d=json.load(open(sys.argv[1], encoding='utf-8'))
alias=[('apple','Apple'),('samsung','Samsung'),('huawei','Huawei'),('xiaomi','Xiaomi'),('tp-link','TP-Link'),('tp link','TP-Link'),('espressif','Espressif (domótica)'),('tuya','Tuya (domótica)'),('hewlett packard','HP'),('hp inc','HP'),('google','Google'),('amazon technologies','Amazon'),('intel corporate','Intel'),('lg electronics','LG'),('lg innotek','LG'),('sony interactive','Sony PlayStation'),('sony','Sony'),('microsoft','Microsoft'),('nintendo','Nintendo'),('zte','ZTE'),('zhongxing','ZTE'),('asustek','ASUS'),('dell','Dell'),('raspberry pi','Raspberry Pi'),('sagemcom','Sagemcom'),('arcadyan','Arcadyan'),('askey','Askey'),('mitrastar','MitraStar'),('zyxel','Zyxel'),('d-link','D-Link'),('netgear','NETGEAR'),('ubiquiti','Ubiquiti'),('avm ','AVM (FRITZ!)'),('technicolor','Technicolor'),('vantiva','Vantiva'),('sercomm','Sercomm'),('realtek','Realtek'),('liteon','Lite-On'),('hon hai','Foxconn'),('guangdong oppo','OPPO'),('oneplus','OnePlus'),('vivo mobile','vivo'),('realme','realme'),('motorola mobility','Motorola'),('lenovo','Lenovo'),('sonos','Sonos'),('signify','Philips Hue'),('philips lighting','Philips Hue'),('roku','Roku'),('murata','Murata'),('azurewave','AzureWave'),('cisco','Cisco'),('seiko epson','Epson'),('canon','Canon'),('brother industries','Brother'),('synology','Synology'),('qnap','QNAP'),('vmware','VMware'),('nokia','Nokia'),('honor device','Honor'),('hisense','Hisense'),('tcl ','TCL'),('shenzhen tcl','TCL'),('hui zhou gaoshengda','Gaoshengda'),('beijing xiaomi','Xiaomi'),('roborock','Roborock'),('beijing roborock','Roborock'),('irobot','iRobot'),('ezviz','EZVIZ'),('hangzhou ezviz','EZVIZ'),('hangzhou hikvision','Hikvision'),('zhejiang dahua','Dahua'),('shelly','Shelly'),('allterco','Shelly'),('comtrend','Comtrend'),('observa','Observa'),('texas instruments','Texas Instruments'),('private','')]
suf=re.compile(r'[\s,.]*\b(co|ltd|inc|llc|corp|corporation|company|limited|gmbh|ag|s\.?a|s\.?r\.?l|b\.?v|a/s|ab|oy|plc|pte|pty|kg|spa|s\.p\.a|sas|incorporated|l\.?l\.?c|international|technologies|technology|electronics|communications?|\(shenzhen\)|industrial)\b\.?[\s,.]*$',re.I)
def name(v):
    f=v.split('\n')[0].strip(); l=f.lower()+' '
    for k,a in alias:
        if l.startswith(k): return a
    while True:
        n=suf.sub('',f).strip(' ,.&(')
        if n==f or len(n)<3: break
        f=n
    if f.isupper() and len(f)>5: f=f.title()
    return f[:32].strip()
g=collections.defaultdict(list)
for k,v in d.items():
    if len(k)!=6 or int(k[1],16)&2: continue
    n=name(v)
    if n and n != 'IEEE Registration Authority': g[n].append(k.upper())
t='\n'.join(n+'\t'+''.join(sorted(p)) for n,p in sorted(g.items()))
b=gzip.compress(t.encode(),9,mtime=0); print(len(d),len(g),len(t),len(b))
open(sys.argv[2],'wb').write(b)
