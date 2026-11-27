import json
import math
from pathlib import Path
import random
import subprocess
import tempfile
import unittest
from evaluation.chart_axis import axis, markers

class AxisTests(unittest.TestCase):
    def test_small_integer_ticks_and_positions(self):
        for n in (1,2,3,4):
            result=axis(list(range(1,n+1)),400,integer=True)
            self.assertEqual(result.ticks,tuple(range(1,n+1)))
            self.assertEqual(result.labels,tuple(str(i) for i in range(1,n+1)))
            self.assertEqual(result.position(1),.5 if n==1 else 0)
        self.assertEqual(axis([1,2,3],400,integer=True).position(2),.5)
        result=axis([10000,20000,30000],180,integer=True)
        self.assertTrue(all(s.endswith('k') for s in result.labels))
        self.assertEqual(len(set(result.labels)),len(result.labels))
        tight=axis([10001,10002,10003],400,integer=True)
        self.assertEqual(tight.labels,('10001','10002','10003'))

    def test_numeric_ranges_units_density_and_no_mutation(self):
        for values in ([0],[3],[-3],[-5,-1],[-2,3],[1e-12,1.001e-12],[2e-9],[.999,.9991]):
            before=list(values)
            for width in (72,140,320,1400):
                for unit in ('','percent','seconds'):
                    result=axis(values,width,unit=unit)
                    self.assertLessEqual(result.lower,min(values));self.assertGreaterEqual(result.upper,max(values))
                    self.assertGreater(result.upper,result.lower)
                    self.assertEqual(len(result.labels),len(set(result.labels)))
                    self.assertTrue(all(b>a for a,b in zip(result.ticks,result.ticks[1:])))
                    self.assertTrue(all(0<=result.position(v)<=1 for v in values))
                    if unit:self.assertTrue(all(s.endswith('%' if unit=='percent' else ' s') for s in result.labels))
            self.assertEqual(values,before)
        self.assertTrue(markers(1,100));self.assertTrue(markers(3,320));self.assertFalse(markers(400,320))
        self.assertLess(len(axis([0,10000],140,integer=True).ticks),len(axis([0,10000],1400,integer=True).ticks))

    def test_short_reward_plot_stays_close_to_real_values(self):
        result=axis([-.3,0,-3.6,9.96],104)
        self.assertLessEqual(result.lower,-3.6)
        self.assertGreaterEqual(result.upper,9.96)
        self.assertLess(result.upper-result.lower,20)

    def test_python_csharp_axes_match(self):
        project=Path(__file__).resolve().parents[2]
        consumer=project/'terraria_mod/tests/TrainingPanel.Tests/bin/Debug/net8.0/TrainingPanel.Tests.dll'
        rng=random.Random(42)
        fixtures=[]
        for width in (100,180,320,640,1400):
            for values in ([1],[1,2],[1,2,3],[1035],[0,10000],[10001,10003],[0,10000000]):
                fixtures.append(dict(values=values,pixels=width,integer=True,unit=''))
            for values in ([0],[-4],[-5,-1],[-2,4],[1e-12,1.001e-12],[.25,.75],[1e8+.001,1e8+.002]):
                for unit in ('','percent','seconds'):
                    fixtures.append(dict(values=values,pixels=width,integer=False,unit=unit))
        for _ in range(60):
            lo=rng.randint(0,100000);hi=lo+rng.randint(1,100000)
            fixtures.append(dict(values=[lo,hi],pixels=rng.randint(80,1400),integer=True,unit=''))
        with tempfile.TemporaryDirectory() as root:
            path=Path(root)/'axes.json';path.write_text(json.dumps(fixtures),encoding='utf-8')
            response=subprocess.run(['dotnet',str(consumer),'--axis',str(path)],capture_output=True,encoding='utf-8',timeout=30)
        self.assertEqual(response.returncode,0,response.stdout+response.stderr)
        actual=json.loads(next(line.removeprefix('AXIS_JSON:') for line in response.stdout.splitlines() if line.startswith('AXIS_JSON:')))
        for fixture,result in zip(fixtures,actual,strict=True):
            expected=axis(fixture['values'],fixture['pixels'],integer=fixture['integer'],unit=fixture['unit'])
            with self.subTest(fixture=fixture):
                for key in ('lower','upper','step'):self.assertTrue(math.isclose(result[key],getattr(expected,key),rel_tol=1e-12,abs_tol=1e-20))
                self.assertEqual(result['labels'],list(expected.labels))
                self.assertEqual(len(result['ticks']),len(expected.ticks))
                for a,b in zip(result['positions'],map(expected.position,expected.ticks)):self.assertAlmostEqual(a,b,places=7)

if __name__=='__main__':unittest.main()
