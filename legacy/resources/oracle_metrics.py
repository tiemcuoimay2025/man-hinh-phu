#!/usr/bin/env python3
"""Send Linux host metrics to the dashboard over a local SSH forward."""

import argparse
import json
from http.server import BaseHTTPRequestHandler, HTTPServer
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import time


GIB = 1024 ** 3
PROC = Path('/proc')
DEFAULT_SERVICES = ('nginx.service', 'docker.service', 'postgresql.service', 'redis.service', 'redis-server.service')


def cpu_ticks():
    with (PROC / 'stat').open() as source:
        fields = [int(value) for value in source.readline().split()[1:9]]
    return sum(fields), fields[3] + fields[4]


def network_counters(interface):
    counters = {}
    for line in (PROC / 'net/dev').read_text().splitlines()[2:]:
        name, _, stats = line.partition(':')
        name = name.strip()
        columns = stats.split()
        if name != 'lo' and len(columns) >= 16 and (not interface or interface == name):
            counters[name] = (int(columns[0]), int(columns[8]))
    return counters


def default_interface():
    for route in (PROC / 'net/route').read_text().splitlines()[1:]:
        fields = route.split()
        if len(fields) > 3 and fields[1] == '00000000' and int(fields[3], 16) & 1:
            return fields[0]
    return None


def network_speed(before, after, elapsed):
    received = sent = 0
    for name, (last_receive, last_send) in before.items():
        if name in after:
            receive, send = after[name]
            received += max(0, receive - last_receive)
            sent += max(0, send - last_send)
    return round(received / elapsed, 1), round(sent / elapsed, 1)


def memory_gib():
    values = {}
    for line in (PROC / 'meminfo').read_text().splitlines():
        key, _, value = line.partition(':')
        if key in ('MemTotal', 'MemAvailable', 'MemFree'):
            values[key] = int(value.split()[0])
    total = values['MemTotal']
    available = values.get('MemAvailable', values.get('MemFree', 0))
    return round(max(0, total - available) * 1024 / GIB, 2), round(total * 1024 / GIB, 2)


def service_states(units):
    tool = shutil.which('systemctl')
    result = {}
    if tool is None:
        return result
    for unit in units:
        try:
            status = subprocess.run([tool, 'show', '--property=LoadState,ActiveState', '--', unit],
                                    stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                                    universal_newlines=True, timeout=1, check=False)
        except (OSError, subprocess.TimeoutExpired):
            continue
        values = dict(line.split('=', 1) for line in status.stdout.splitlines() if '=' in line)
        if status.returncode == 0 and values.get('LoadState') == 'loaded':
            label = unit[:-len('.service')]
            if label == 'redis-server':
                label = 'redis'
            result[label] = result.get(label, False) or values.get('ActiveState') == 'active'
    return result


def snapshot(args):
    interface = args.interface or default_interface()
    start_cpu, start_idle = cpu_ticks()
    before = network_counters(interface)
    start = time.monotonic()
    time.sleep(0.25)
    after = network_counters(interface)
    elapsed = time.monotonic() - start
    end_cpu, end_idle = cpu_ticks()
    total_ticks, idle_ticks = end_cpu - start_cpu, end_idle - start_idle
    cpu = round(100 * max(0, min(1, 1 - idle_ticks / total_ticks)), 1) if total_ticks > 0 else None
    rx, tx = network_speed(before, after, elapsed)
    used, total = memory_gib()
    disk = shutil.disk_usage(args.disk)
    uptime = float((PROC / 'uptime').read_text().split()[0])
    return {'name': args.name, 'cpu_percent': cpu, 'vcpu': os.cpu_count(),
            'ram_used_gib': used, 'ram_total_gib': total,
            'disk_used_gib': round(disk.used / GIB, 2), 'disk_total_gib': round(disk.total / GIB, 2),
            'uptime_days': round(uptime / 86400, 2), 'rx_bytes_per_second': rx, 'tx_bytes_per_second': tx,
            'services': service_states(args.service)}


class MetricsHandler(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path != '/metrics':
            self.send_error(404)
            return
        try:
            data = json.dumps(snapshot(self.server.settings), allow_nan=False).encode('utf-8')
        except (OSError, ValueError, KeyError, IndexError) as error:
            self.log_error('Unable to collect metrics: %s', error)
            self.send_error(503, 'Metrics unavailable')
            return
        self.send_response(200)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Cache-Control', 'no-store')
        self.send_header('Content-Length', str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_request(self, code='-', size='-'):
        if code != 200:
            super().log_request(code, size)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--port', type=int, default=18765)
    parser.add_argument('--stdio', action='store_true', help='Return one sample per request over SSH.')
    parser.add_argument('--name', default=socket.gethostname())
    parser.add_argument('--disk', default='/')
    parser.add_argument('--interface', help='Interface with traffic to display. Defaults to the IPv4 default route.')
    parser.add_argument('--service', action='append', help='Systemd unit ending in .service. Repeat for each unit.')
    args = parser.parse_args()
    if args.service is None:
        args.service = DEFAULT_SERVICES
    if any(not unit.endswith('.service') or unit.startswith('-') for unit in args.service):
        parser.error('Specify systemd units ending in .service.')
    if args.stdio:
        for request in sys.stdin:
            if request.strip() != 'metrics':
                break
            print(json.dumps(snapshot(args), allow_nan=False), flush=True)
        return
    with HTTPServer(('127.0.0.1', args.port), MetricsHandler) as server:
        server.settings = args
        print('Metrics available on 127.0.0.1:{}/metrics'.format(args.port), flush=True)
        server.serve_forever()


if __name__ == '__main__':
    main()
