using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
namespace TerrariaRLBridge.Training;

// 与 evaluation/chart_axis.py 同规则；只影响显示，不改写数据。
public sealed record ChartAxis(double Lower,double Upper,double Step,double[] Ticks,string[] Labels)
{
    public double Position(double value) => (value-Lower)/(Upper-Lower);
    private static double Nice(double value) {
        double power=Math.Pow(10,Math.Floor(Math.Log10(value))),fraction=value/power;
        return new[]{1d,2,5,10}.First(m=>fraction<=m*(1+1e-12))*power;
    }
    public static string Label(double value,double step,string unit="",bool compact=false) {
        double factor=unit=="percent"?100:1,v=value*factor,s=step*factor;
        string suffix=unit=="percent"?"%":unit=="seconds"?" s":"";
        if(compact){v/=1000;s/=1000;suffix="k";}
        if(Math.Abs(v)<s*1e-8)v=0;
        int decimals=Math.Max(0,-(int)Math.Floor(Math.Log10(s)+1e-10));
        if(v!=0 && (decimals>6 || Math.Abs(v)>=1e9)) {
            int exponent=(int)Math.Floor(Math.Log10(Math.Abs(v)));
            int precision=Math.Clamp(exponent-(int)Math.Floor(Math.Log10(s)+1e-10),0,14);
            string mantissa=(v/Math.Pow(10,exponent)).ToString("F"+precision,CultureInfo.InvariantCulture);
            if(precision>0)mantissa=mantissa.TrimEnd('0').TrimEnd('.');
            return mantissa+"e"+exponent.ToString(CultureInfo.InvariantCulture)+suffix;
        }
        string text=v.ToString("F"+Math.Min(decimals,14),CultureInfo.InvariantCulture);
        if(text.Contains('.'))text=text.TrimEnd('0').TrimEnd('.');
        return text+suffix;
    }
    public static ChartAxis Create(IEnumerable<double> source,double pixels,bool integer=false,string unit="",Func<string,double> measure=null) {
        var values=source.Where(double.IsFinite).ToArray();
        if(values.Length==0)throw new ArgumentException("axis_requires_finite_values");
        if(integer && values.Any(v=>v!=Math.Truncate(v)))throw new ArgumentException("integer_axis_requires_integer_data");
        double lo=values.Min(),hi=values.Max();
        measure??=text=>text.Length*7;
        int capacity=Math.Clamp((int)Math.Floor(Math.Max(1,pixels)/(integer?60:24))+1,2,12);
        if(integer && lo==hi)return new(lo-.5,hi+.5,1,new[]{lo},new[]{Label(lo,1)});
        if(!integer){double pad=hi>lo?(hi-lo)*.05:lo!=0?Math.Abs(lo)*.05:1;lo-=pad;hi+=pad;}
        double step=Nice((hi-lo)/(capacity-1));if(integer)step=Math.Max(1,step);
        if(!integer){double edge=Nice((hi-lo)/20);lo=Math.Floor(lo/edge)*edge;hi=Math.Ceiling(hi/edge)*edge;}
        for(int attempt=0;attempt<40;attempt++) {
            double first=Math.Ceiling(lo/step-1e-10);
            double last=Math.Floor(hi/step+1e-10);
            var ticks=new List<double>();
            for(int i=0;i<=last-first;i++)ticks.Add((first+i)*step);
            if(ticks.Count==0)ticks.Add(values.Min());
            double lower=lo,upper=hi;
            bool compact=integer && Math.Max(Math.Abs(lo),Math.Abs(hi))>=10000 && step>=1000;
            var labels=ticks.Select(t=>Label(t,step,unit,compact)).ToArray();
            bool crowded=ticks.Count>capacity;
            if(integer)for(int i=0;i<ticks.Count-1;i++)
                crowded|=(ticks[i+1]-ticks[i])/(upper-lower)*pixels<(measure(labels[i])+measure(labels[i+1]))/2+12;
            if(!crowded)return new(lower,upper,step,ticks.ToArray(),labels);
            step=Nice(step*1.01);
        }
        throw new ArgumentException("axis_layout_failed");
    }
    public static bool Markers(int count,double pixels)=>count<=Math.Max(1,Math.Floor(pixels/12));
}
