"""Runs the dove-lab collections with Dove's command line and checks every expectation.

Tests inside the collections cover normal answers. Requests whose description starts with
"EXPECT-ERROR: <text>" must fail inside Dove with a message containing <text>.

  python lab/attacks/run.py <Dove.exe> <environment.json> [collection ...]
"""
import json
import re
import subprocess
import sys
import time


def expectations(path):
    out = {}

    def walk(items, prefix):
        for it in items:
            if "item" in it:
                walk(it["item"], prefix + it["name"] + "/")
                continue
            desc = (it.get("request", {}).get("description") or "")
            if desc.startswith("EXPECT-ERROR:"):
                out[prefix + it["name"]] = desc.split(":", 1)[1].strip()

    walk(json.load(open(path, encoding="utf-8"))["item"], "")
    return out


def run(exe, env, col):
    t = time.time()
    p = subprocess.run([exe, "run", col, "-e", env, "--allow-script-requests"], capture_output=True, text=True, encoding="utf-8", errors="replace")
    secs = time.time() - t
    blocks, cur = {}, None
    for line in p.stdout.splitlines():
        m = re.match(r"^→ (.*)$", line)
        if m:
            cur = m.group(1).strip()
            blocks[cur] = []
        elif cur:
            blocks[cur].append(line)
    return blocks, secs


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    exe, env, cols = sys.argv[1], sys.argv[2], sys.argv[3:]
    bad = 0
    for col in cols:
        exp = expectations(col)
        blocks, secs = run(exe, env, col)
        print("\n== %s (%.0f s)" % (col.replace("\\", "/").split("/")[-1], secs))
        for name, lines in blocks.items():
            text = "\n".join(lines)
            err = next((l.strip() for l in lines if l.strip().startswith("ERROR:")), None)
            fails = [l.strip() for l in lines if l.strip().startswith("✘")]
            if name in exp:
                ok = err is not None and exp[name].lower() in err.lower()
                verdict = "SAFE" if ok else "FINDING"
                detail = err or "no error: the request completed"
            else:
                ok = not fails and err is None
                verdict = "SAFE" if ok else "FINDING"
                detail = "; ".join(fails) or (err or "all tests passed")
            if not ok:
                bad += 1
            print("  [%s] %s :: %s" % (verdict, name, detail[:200]))
            for l in lines:
                if "redirect" in l or "headers seen" in l or "not sent" in l:
                    print("        " + re.sub(r"k=[0-9a-f]+", "k=(lab key)", l.strip())[:220])
    print("\nfindings: %d" % bad)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
