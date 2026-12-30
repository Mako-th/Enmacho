#nullable enable

namespace TH09.Layer0.Generated;

internal static class Layer0Schema
{
    public const int StatementCount = 5;

    public const int TableCount = 4;

    public const string Fingerprint = "6e13f68d7f38593e";

    public static readonly string[] Statements =
    [
        "CREATE TABLE column_lists (\n  id INTEGER PRIMARY KEY,\n  names TEXT NOT NULL\n)",
        "CREATE TABLE session_ticks (\n  session_id INTEGER NOT NULL,\n  segment_no INTEGER NOT NULL,\n  record_version INTEGER NOT NULL,\n  source_kind TEXT NOT NULL,\n  lost_records INTEGER NOT NULL,\n  torn_records INTEGER NOT NULL,\n  tick_count INTEGER NOT NULL,\n  columns_id INTEGER NOT NULL,\n  encoding TEXT NOT NULL,\n  blob BLOB NOT NULL,\n  PRIMARY KEY (session_id, segment_no)\n)",
        "CREATE TABLE session_hit_windows (\n  session_id INTEGER NOT NULL,\n  window_no INTEGER NOT NULL,\n  first_seq INTEGER NOT NULL,\n  first_frame INTEGER,\n  tick_count INTEGER NOT NULL,\n  slot_count INTEGER NOT NULL,\n  quant TEXT NOT NULL,\n  hits TEXT NOT NULL,\n  lost_ticks INTEGER NOT NULL DEFAULT 0,\n  columns_id INTEGER NOT NULL,\n  encoding TEXT NOT NULL,\n  blob BLOB NOT NULL,\n  PRIMARY KEY (session_id, window_no)\n)",
        "CREATE TABLE hit_window_features (\n  session_id INTEGER NOT NULL,\n  window_no INTEGER NOT NULL,\n  event_no INTEGER NOT NULL,\n  analysis_version INTEGER NOT NULL,\n  seq INTEGER NOT NULL,\n  side INTEGER NOT NULL,\n  trigger TEXT NOT NULL,\n  json TEXT NOT NULL,\n  PRIMARY KEY (session_id, window_no, event_no)\n)",
        "CREATE INDEX idx_hwf_session ON hit_window_features(session_id)",
    ];

    public const string ColumnListTable = "column_lists";

    public static readonly string[] Tables =
    [
        ColumnListTable,
        "session_ticks",
        "session_hit_windows",
        "hit_window_features",
    ];

    public static readonly string[] Indexes =
    [
        "idx_hwf_session",
    ];

    public const string SourceKindTick = "tick";

    public const string Encoding = "predict-brotli-v2";

    public const int PendingTickLimit = 7200;

    public const bool VerifyDefault = true;

    public const int LibraryMaxSegmentTicks = 120000;

    public const int CaptureSegmentTicks = 20000;

    public const int BusyTimeoutMs = 5000;

    public const string SynchronousWal = "NORMAL";
}
