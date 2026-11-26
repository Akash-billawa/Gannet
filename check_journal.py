import sqlite3

con = sqlite3.connect(r'C:\Users\Akash\AppData\Local\ReaDM\journal\observer-journal.db')
cur = con.cursor()
tables = [t[0] for t in cur.execute("SELECT name FROM sqlite_master WHERE type='table'").fetchall()]
print('Tables:', tables)
for t in tables:
    count = cur.execute(f"SELECT COUNT(*) FROM {t}").fetchone()[0]
    print(f"Table {t}: {count} rows")
    rows = cur.execute(f"SELECT * FROM {t} ORDER BY rowid DESC LIMIT 10").fetchall()
    for r in rows:
        print("  ", str(r)[:200])
