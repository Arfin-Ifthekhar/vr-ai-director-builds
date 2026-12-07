"""Reports a final failure to the catalog service. Usage: report.py <status> <message>"""
import sys

from common import report

STATUSES = {"failed", "cancelled"}
status = sys.argv[1] if len(sys.argv) > 1 and sys.argv[1] in STATUSES else "failed"
report(status, sys.argv[2] if len(sys.argv) > 2 else "The build failed. Open the run log for details.")
