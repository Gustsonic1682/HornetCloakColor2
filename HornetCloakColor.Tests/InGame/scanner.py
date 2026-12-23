"""Convert [ScanProfile] records in BepInEx logs to CSV for comparing builds."""

import argparse
import csv
from pathlib import Path
import sys


def records(path):
    with path.open(encoding="utf-8", errors="replace") as log:
        for line in log:
            _, marker, record = line.partition("[ScanProfile] ")
            if marker:
                scene, frame, phase, count, total, peak = record.rsplit(maxsplit=5)
                yield path.stem, scene, int(frame), phase, int(count), float(total), float(peak)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("files", type=Path, nargs="+")
    args = parser.parse_args()
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow(["run", "scene", "report_frame", "phase", "calls", "total_ms", "peak_call_ms"])
    for path in args.files:
        writer.writerows(records(path))
