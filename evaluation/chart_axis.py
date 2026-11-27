"""Display-only nice axes; kept equivalent to Training/ChartAxis.cs."""
import math
from dataclasses import dataclass

@dataclass(frozen=True)
class Axis:
    lower: float
    upper: float
    step: float
    ticks: tuple
    labels: tuple

    def position(self, value):
        return (value-self.lower)/(self.upper-self.lower)

def nice(value):
    power=10**math.floor(math.log10(value))
    fraction=value/power
    return next(m*power for m in (1,2,5,10) if fraction <= m*(1+1e-12))

def label(value, step, unit='', compact=False):
    factor=100 if unit=='percent' else 1
    v,s=value*factor,step*factor
    suffix='%' if unit=='percent' else ' s' if unit=='seconds' else ''
    if compact:
        v/=1000; s/=1000; suffix='k'
    if abs(v)<s*1e-8: v=0.
    decimals=max(0,-math.floor(math.log10(s)+1e-10))
    if v and (decimals>6 or abs(v)>=1e9):
        exponent=math.floor(math.log10(abs(v)))
        precision=max(0,min(14,exponent-math.floor(math.log10(s)+1e-10)))
        text=f'{v/10**exponent:.{precision}f}'.rstrip('0').rstrip('.') if precision else f'{v/10**exponent:.0f}'
        return text+'e'+str(exponent)+suffix
    text=f'{v:.{min(decimals,14)}f}'
    if '.' in text: text=text.rstrip('0').rstrip('.')
    return text+suffix

def axis(values, pixels, *, integer=False, unit='', measure=None):
    values=[v for v in values if math.isfinite(v)]
    if not values: raise ValueError('axis_requires_finite_values')
    lo,hi=min(values),max(values)
    if integer and any(v!=int(v) for v in values): raise ValueError('integer_axis_requires_integer_data')
    measure=measure or (lambda text: len(text)*7)
    capacity=max(2,min(12,math.floor(max(1,pixels)/(60 if integer else 24))+1))
    if integer and lo==hi:
        return Axis(lo-.5,hi+.5,1,(lo,),(label(lo,1),))
    if not integer:
        pad=(hi-lo)*.05 if hi>lo else (abs(lo)*.05 if lo else 1)
        lo-=pad;hi+=pad
    step=nice((hi-lo)/(capacity-1))
    if integer: step=max(1,step)
    if not integer:
        edge=nice((hi-lo)/20)
        lo=math.floor(lo/edge)*edge;hi=math.ceil(hi/edge)*edge
    for _ in range(40):
        first=math.ceil(lo/step-1e-10)
        last=math.floor(hi/step+1e-10)
        ticks=tuple(i*step for i in range(first,last+1))
        if not ticks: ticks=(min(values),)
        lower,upper=lo,hi
        compact=integer and max(abs(lo),abs(hi))>=10000 and step>=1000
        labels=tuple(label(t,step,unit,compact) for t in ticks)
        crowded=len(ticks)>capacity
        if integer:
            crowded |= any((b-a)/(upper-lower)*pixels < (measure(labels[i])+measure(labels[i+1]))/2+12
                           for i,(a,b) in enumerate(zip(ticks,ticks[1:])))
        if not crowded: return Axis(lower,upper,step,ticks,labels)
        step=nice(step*1.01)
    raise ValueError('axis_layout_failed')

def markers(count, pixels):
    return count<=max(1,math.floor(pixels/12))
