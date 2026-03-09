"""
Fake Redis Proxy — accepts TCP connections but never speaks Redis protocol.
Simulates Azure AMR proxy when the backend shard is dead:
  TCP handshake succeeds, AUTH/PING get no valid response → timeout/failure.

Usage:
  python FakeProxy.py
  (then point your test app at localhost:6380)
"""
import socket
import threading
import time

PORT = 6380

def handle_client(conn, addr):
    print(f"[{time.strftime('%H:%M:%S')}] TCP ACCEPTED from {addr} — holding connection (no Redis response)")
    try:
        while True:
            data = conn.recv(1024)
            if not data:
                break
            # Receive AUTH/PING but never respond — simulates dead backend behind proxy
            print(f"[{time.strftime('%H:%M:%S')}]   Received {len(data)} bytes from {addr} (swallowed)")
    except Exception:
        pass
    finally:
        conn.close()
        print(f"[{time.strftime('%H:%M:%S')}] DISCONNECTED {addr}")

server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
server.bind(('127.0.0.1', PORT))
server.listen(100)
print(f"Fake proxy listening on localhost:{PORT}")
print(f"TCP connections will be ACCEPTED but Redis commands will get no response.")
print(f"This simulates: Pod -> Proxy (alive) -> Shard (dead)")
print()

while True:
    conn, addr = server.accept()
    threading.Thread(target=handle_client, args=(conn, addr), daemon=True).start()
