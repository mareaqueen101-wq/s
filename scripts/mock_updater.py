import http.server
import json
import os
import socketserver

PORT = 8000
DIRECTORY = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

def find_latest_installer():
    files = [f for f in os.listdir(DIRECTORY) if f.startswith("OasisBot-Setup-") and f.endswith(".exe")]
    if not files:
        return None
    # Sort by modification time to get the latest
    files.sort(key=lambda x: os.path.getmtime(os.path.join(DIRECTORY, x)), reverse=True)
    return files[0]

def get_mock_json():
    installer = find_latest_installer()
    version = "99.99.99"  # force update
    return [
        {
            "tag_name": f"v{version}",
            "prerelease": True,
            "assets": [
                {
                    "name": f"OasisBot-Setup-{version}.exe",
                    "browser_download_url": f"http://localhost:{PORT}/{installer}",
                }
            ],
            "body": "### Changes\n- Automated update testing\n- Fixed something important"
        }
    ]

class Handler(http.server.SimpleHTTPRequestHandler):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=DIRECTORY, **kwargs)

    def do_GET(self):
        if self.path == "/update.json":
            self.send_response(200)
            self.send_header("Content-type", "application/json")
            self.end_headers()
            self.wfile.write(json.dumps(get_mock_json(), indent=2).encode())
            return

        requested = self.path.lstrip("/")
        if requested.startswith("OasisBot-Setup-") and requested.endswith(".exe") and "/" not in requested and "\\" not in requested:
            return super().do_GET()

        self.send_error(404, "Not Found")

if __name__ == "__main__":
    if not any(f.startswith("OasisBot-Setup-") for f in os.listdir(DIRECTORY)):
        dummy_exe = os.path.join(DIRECTORY, "OasisBot-Setup-99.99.99.exe")
        if not os.path.exists(dummy_exe):
            with open(dummy_exe, "wb") as f:
                f.write(b"This is a dummy installer for testing purposes.")

    print(f"Starting test server at http://127.0.0.1:{PORT}")
    print(f"Serving mock installer artifacts from: {DIRECTORY}")
    print(f"Mocking updates at: http://127.0.0.1:{PORT}/update.json")

    with socketserver.TCPServer(("127.0.0.1", PORT), Handler) as httpd:
        try:
            httpd.serve_forever()
        except KeyboardInterrupt:
            print("\nStopping server...")
