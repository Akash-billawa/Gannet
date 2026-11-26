import sqlite3, json

con = sqlite3.connect(r'C:\Users\Akash\AppData\Local\ReaDM\journal\observer-journal.db')
cur = con.cursor()
rows = cur.execute("SELECT seq, ts_utc, torrent_id, kind, evidence_json FROM events WHERE kind LIKE '%torrent%' ORDER BY seq DESC LIMIT 10").fetchall()
for r in rows:
    print(r[0], r[1], r[2], r[3])
    print("  Payload:", r[4])
