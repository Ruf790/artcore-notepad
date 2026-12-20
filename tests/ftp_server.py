"""ftp_server.py ftp|ftps PORT — a server for the RealFtp test: user / пароль1, a temporary folder, a self-made certificate. Needs pyftpdlib, pyopenssl."""
import logging, subprocess, sys, tempfile
from pyftpdlib.authorizers import DummyAuthorizer
from pyftpdlib.handlers import FTPHandler, TLS_FTPHandler
from pyftpdlib.servers import ThreadedFTPServer
logging.basicConfig(level=logging.ERROR)
h = FTPHandler
if sys.argv[1] == "ftps":
    h = TLS_FTPHandler
    pem = tempfile.mktemp(".pem")
    subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-keyout", pem, "-out", pem + ".crt", "-days", "2", "-subj", "/CN=other.example"], check=True, capture_output=True)
    with open(pem, "a") as f: f.write(open(pem + ".crt").read())
    h.certfile, h.tls_control_required, h.tls_data_required = pem, True, True
h.authorizer = DummyAuthorizer()
h.authorizer.add_user("user", "пароль1", tempfile.mkdtemp(), perm="elradfmwMT")
ThreadedFTPServer(("127.0.0.1", int(sys.argv[2])), h).serve_forever()
