"""Original synthesized Quad effects; no sampled third-party content.
Farm nature/player clips are reused from the same user's original synthesis.
Run with Python standard library. Does not change Unity settings or metadata.
"""
from pathlib import Path
from math import sin, cos, pi, exp, tanh
from random import Random
import array, wave, shutil, json

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Assets' / 'QuadAudio' / 'Clips'
FARM = Path('C:/Users/Mike1/CyberAg+SynBio_FarmModel/Assets/Farm/Audio')
RATE = 32000
OUT.mkdir(parents=True, exist_ok=True)
metrics = {}

def write(name, data, peak=.65):
    maximum = max(abs(v) for v in data) or 1
    scale = min(1, peak / maximum)
    # Short fades eliminate clicks at either edge; looping clips also meet at zero.
    n = min(640, len(data)//10)
    for i in range(n):
        f = .5 - .5*cos(pi*i/n)
        data[i] *= f; data[-i-1] *= f
    pcm = array.array('h', (int(max(-1, min(1, v*scale))*32767) for v in data))
    with wave.open(str(OUT/(name+'.wav')), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE); w.writeframes(pcm.tobytes())
    metrics[name] = {'seconds':round(len(data)/RATE,3),'peak':round(max(abs(v*scale) for v in data),4)}

def effect(name, seconds, voices, noise=.0, cutoff=.05, decay=5., seed=1, peak=.65):
    rng=Random(seed); filt=0; data=[]
    for i in range(round(seconds*RATE)):
        t=i/RATE; u=t/seconds; filt += cutoff*(rng.uniform(-1,1)-filt)
        env=(1-exp(-t*180))*exp(-t*decay)
        tone=sum(a*sin(2*pi*(f*t + sweep*t*t/2)) for f,a,sweep in voices)
        data.append((tone+noise*filt)*env)
    write(name,data,peak)

def chime(name, pitches, spacing=.12):
    data=[0.] * int((len(pitches)*spacing+.8)*RATE)
    for j, f in enumerate(pitches):
        start=int(j*spacing*RATE)
        for k in range(min(int(.8*RATE),len(data)-start)):
            t=k/RATE; env=(1-exp(-t*150))*exp(-t*7)
            data[start+k] += env*(.25*sin(2*pi*f*t)+.07*sin(2*pi*f*2.01*t))
    write(name,data,.55)

effect('Bow Draw', .7, [(180,.05,50),(360,.025,110)], .85,.08,1.5)
effect('Bow Nock', .16, [(1350,.14,0),(530,.14,0)], .6,.65,35)
effect('Bow Release', .48, [(135,.32,-90),(271,.12,-160),(710,.045,-250)], .6,.4,12)
effect('Arrow Impact', .32, [(185,.3,0),(510,.10,0),(1100,.04,0)], 1.2,.65,20)
effect('Block Snap', .22, [(410,.23,0),(1180,.1,0)], 1.1,.3,24)
effect('Ring Impact', .6, [(620,.16,0),(1030,.13,0),(1890,.09,0),(2540,.04,0)], .5,.45,7)
effect('Mammoth Step', .65, [(43,.36,-12),(80,.18,-25)], 1.7,.025,9)
# Low, breathy creature vocalization; deliberately quiet rather than a startling roar.
data=[]; rng=Random(44); filt=0
for i in range(int(1.7*RATE)):
    t=i/RATE; env=sin(pi*t/1.7)**2
    filt += .018*(rng.uniform(-1,1)-filt)
    vibrato=.016*sin(2*pi*4*t)
    f=57*t+6*sin(t*2.3)+vibrato
    data.append(env*(.23*sin(2*pi*f)+.11*sin(2*pi*f*2)+.06*sin(2*pi*f*3)+filt))
write('Mammoth Call',data,.6)
data=[]; rng=Random(45); filt=0
for i in range(12*RATE):
    t=i/RATE; filt += .022*(rng.uniform(-1,1)-filt)
    breath=(.5-.5*cos(2*pi*t/4))**2
    data.append(breath*(2.5*filt+.035*sin(2*pi*49*t)))
write('Mammoth Breathing',data,.5)
effect('Paper Rustle', .48, [], 1.8,.6,4,seed=99)
effect('Portal', 1.0, [(190,.09,360),(287,.06,530)], 1.0,.07,2)
effect('Respawn', .8, [(360,.15,-220),(540,.07,-330)], .5,.02,3)
chime('Score',[659,880]); chime('Celebration',[523,659,784,1046])
chime('Checkpoint',[523,698,880]); chime('Discovery',[587,740,988])
chime('Timer Start',[440,660]); chime('Timer Fail',[440,330,220],.17)
chime('Arrival',[523,659,784]); chime('Navigation Start',[440,587])
effect('UI Select', .09, [(1100,.12,0)], .08,.3,40)
effect('UI Back', .12, [(720,.1,-1300)], 0,.1,30)
effect('Mammoth Capture', .65, [(110,.13,-55),(165,.07,-80)], .35,.04,5)

for name in ['Orchard Wind','Orchard Birds']:
    shutil.copy2(FARM/(name+'.wav'),OUT/(name+'.wav'))
for p in (FARM/'Player').glob('*.wav'):
    shutil.copy2(p,OUT/p.name)
(ROOT/'Tools'/'QuadAudio'/'synthesis-report.json').write_text(json.dumps(metrics,indent=2)+'\n')
print(f'Created {len(metrics)} original effects and copied 11 original farm clips into {OUT}')
