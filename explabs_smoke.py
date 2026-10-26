import os
import sys
import json
import urllib.request
import urllib.error

def main():
    api_key = os.environ.get("EXPLABS_API_KEY")
    if not api_key:
        print("Error: EXPLABS_API_KEY environment variable is not set.", file=sys.stderr)
        sys.exit(1)

    model = sys.argv[1] if len(sys.argv) > 1 else "glm-5.3-uncensored"
    url = "https://api.experientiallabs.ai/v1/chat/completions"

    # Minimal body: model + messages only (no sampling params)
    payload = {
        "model": model,
        "messages": [
            {"role": "user", "content": "Hello, confirm you are working."}
        ]
    }

    req = urllib.request.Request(
        url,
        data=json.dumps(payload).encode("utf-8"),
        headers={
            "Authorization": f"Bearer {api_key}",
            "Content-Type": "application/json"
        }
    )

    print(f"Calling {url} with model: {model}...")
    try:
        with urllib.request.urlopen(req) as resp:
            data = json.loads(resp.read().decode("utf-8"))
            print("Status:", resp.status)
            content = data.get("choices", [{}])[0].get("message", {}).get("content", "")
            print("Response:", content)
            usage = data.get("usage", {})
            print("Usage:", usage)
            if "cost" in data:
                print("Cost:", data["cost"])
    except urllib.error.HTTPError as e:
        error_body = e.read().decode("utf-8")
        print(f"HTTPError {e.code}: {error_body}", file=sys.stderr)
        sys.exit(e.code)
    except Exception as e:
        print(f"Error: {e}", file=sys.stderr)
        sys.exit(1)

if __name__ == "__main__":
    main()
