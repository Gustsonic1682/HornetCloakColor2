#!/usr/bin/env bash
# Rebuild just the measured 2.0 code paths from the last commit and the pre-refactor fix.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
cd "$root"
ssmp=$(realpath "${1:-../SSMP/bin/Release/netstandard2.1/SSMP.dll}")
work=$(mktemp -d)
echo "Results in $work"
mkdir "$work/base"
git archive 209e99e1ab7d019d438e86538e50021de0e59eee | tar -x -C "$work/base"
(cd "$work/base"; git apply "$here/ClientAddon.patch")
sed -i 's/private sealed class FakeRuntimeHost/internal sealed class FakeRuntimeHost/' "$work/base/HornetCloakColor.Tests/RegressionReproTests.cs"
for version in base current; do
    src=$root
    baseline=false
    if [[ $version == base ]]; then src=$work/base; baseline=true; fi
    dotnet build "$src/HornetCloakColor.Tests" -c Release -p:SSMPDll="$ssmp" \
        -p:SilksongPluginsFolder= -p:SkipThunderstorePack=true \
        -p:CustomAfterMicrosoftCommonTargets="$here/add.targets"
    cp -r "$src/HornetCloakColor.Tests/bin/Release/net10.0" "$work/$version-tests"
    dotnet build "$here" -c Release -p:Baseline=$baseline -p:ModRoot="$src" -o "$work/$version-render"
done
export DOTNET_TieredCompilation=0
for version in base current current base; do
    dotnet "$work/$version-render/Headless.dll" >>"$work/$version-render.txt"
    HCC_RESULTS="$work/$version-state.txt" dotnet vstest "$work/$version-tests/HornetCloakColor.Tests.dll" \
        --TestCaseFilter:FullyQualifiedName~Bench.Measure
done
python3 - "$work" <<'PY'
import pathlib, statistics, sys
from collections import defaultdict
for test in ('render','state'):
    results = defaultdict(list)
    for v in ('base','current'):
        rows = defaultdict(list)
        for line in (pathlib.Path(sys.argv[1])/f'{v}-{test}.txt').read_text().splitlines():
            scenario, ns, allocated, *_ = line.split()
            rows[scenario].append(float(ns))
            if int(allocated): print(v, scenario, allocated, 'allocated bytes')
        for k, samples in rows.items(): results[k].append(statistics.median(samples))
    for k, (a,b) in results.items(): print(test, k, a, b, round(100*(1-b/a),1))
PY
