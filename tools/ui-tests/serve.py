#!/usr/bin/env python3
"""Static file server for the UI tests: usage: serve.py <directory> <port>

Like `python -m http.server`, but pins the MIME types browsers care about. On Windows, mimetypes.guess_type()
consults HKEY_CURRENT_USER\\SOFTWARE\\Classes, and some machines have that key reassign '.js' to text/plain (seen
from other installed software) -- browsers refuse to run a <script type="module"> served with that type, which
breaks every page silently and fails nearly the whole suite with no link back to this cause.

The types are set on the handler's extensions_map, which guess_type() checks before the mimetypes module on every
supported Python. mimetypes.add_type() would not do: on Python 3.8 the handler copies mimetypes.types_map when
http.server is imported, so later additions never reach it.
"""
import functools
import http.server
import sys


class Handler(http.server.SimpleHTTPRequestHandler):
    # HTTP/1.1 keeps a connection open for the next file. With Python's default, HTTP/1.0, every response closed its
    # connection, and the panel loads about 140 scripts: each page load opened as many connections. A closed connection
    # holds its local port for a while (TIME_WAIT, 2 minutes on Windows), so a full run went through the 16,384 ports
    # Windows lends by default and pages failed in bursts with net::ERR_ADDRESS_IN_USE. Keep-alive needs a length on
    # every response, and http.server gives one to files, directory listings, redirects and errors.
    # Set here, not through http.server.test(protocol=...): test() sets it on the HandlerClass it is given, which below
    # is the functools.partial, so it would never reach this class.
    protocol_version = 'HTTP/1.1'
    extensions_map = {
        **http.server.SimpleHTTPRequestHandler.extensions_map,
        '.js': 'text/javascript',
        '.mjs': 'text/javascript',
        '.css': 'text/css',
        '.json': 'application/json',
    }

    def log_request(self, code='-', size='-'):
        # Keep errors and diagnostics visible without logging every asset load and cache hit.
        if isinstance(code, int) and (200 <= code < 300 or code == 304):
            return
        super().log_request(code, size)


class Server(http.server.ThreadingHTTPServer):
    # socketserver's default listen backlog is 5. The panel loads dozens of modules at once and the suite runs several
    # workers; Windows refuses connections once the backlog is full (Linux queues them), which shows up as
    # net::ERR_CONNECTION_REFUSED and page loads that half-fail.
    request_queue_size = 128


directory, port = sys.argv[1], int(sys.argv[2])
http.server.test(HandlerClass=functools.partial(Handler, directory=directory), ServerClass=Server, port=port, bind='127.0.0.1')
