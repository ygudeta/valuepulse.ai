import socket, struct, sys
s=socket.socket(); s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1); s.bind(("127.0.0.1", 55432)); s.listen(5); s.settimeout(40)
seen=[]
try:
    while True:
        c,_=s.accept(); c.settimeout(10)
        try:
            n=struct.unpack("!I", c.recv(4))[0]; body=c.recv(n-4)
            if struct.unpack("!I", body[:4])[0]==80877103:  # SSLRequest -> refuse SSL, read the real startup
                c.sendall(b"N"); n=struct.unpack("!I", c.recv(4))[0]; body=c.recv(n-4)
            c.sendall(b"R"+struct.pack("!II", 8, 3))     # AuthenticationCleartextPassword
            t=c.recv(1); n=struct.unpack("!I", c.recv(4))[0]; pw=c.recv(n-4).rstrip(b"\0")
            seen.append(len(pw)); print("password received, length", len(pw), flush=True)
            c.sendall(b"E"+struct.pack("!I", 4+len(b"SFATAL\0C28P01\0Mfake\0\0"))+b"SFATAL\0C28P01\0Mfake\0\0")
        except Exception as e: print("conn:", type(e).__name__, flush=True)
        finally: c.close()
except socket.timeout: pass
print("done; lengths:", seen)
