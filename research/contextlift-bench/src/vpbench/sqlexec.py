"""Read-only SQLite execution with a time limit and a row cap."""
import sqlite3
import time

from . import config, data


class SqlTimeout(Exception):
    pass


def execute(db_id, sql, timeout_s=config.SQL_TIMEOUT_S, max_rows=config.MAX_RESULT_ROWS):
    """Run `sql` on a read-only connection. Returns (rows, elapsed_ms). Raises sqlite3.Error or SqlTimeout."""
    con = sqlite3.connect(f"file:{data.db_path(db_id)}?mode=ro", uri=True, check_same_thread=False)
    deadline = time.monotonic() + timeout_s
    con.set_progress_handler(lambda: 1 if time.monotonic() > deadline else 0, 10_000)
    start = time.monotonic()
    try:
        cur = con.execute(sql)
        rows = cur.fetchmany(max_rows + 1)
        if len(rows) > max_rows:
            raise sqlite3.OperationalError(f"result exceeds {max_rows} rows")
        return rows, round((time.monotonic() - start) * 1000)
    except sqlite3.OperationalError as e:
        if "interrupted" in str(e):
            raise SqlTimeout(f"timeout after {timeout_s}s") from e
        raise
    finally:
        con.close()
