// Copyright (c) 2026 Akino n-hatanaka
// Licensed under the Nexus Transformation License 1.0.
// See LICENSE file in the project root for full license information.

namespace NxRebuild.shared {
    public enum NxOperationErrorCode {
        None = 0,
        // 通信
        NetworkError,
        Timeout,
        HttpError,
        ResponseParseError,
        // DB
        DbError,
        TransactionFailed,

        // API
        ServerException,

        //BaseDataObjMgr間のデータコピー
        DataTypeMismatch,
        ReceiveFailed,


        // その他
        Unknown
    }

    // 同期1件分: DataId と、そのデータの TblToJson の結果
    public class SyncItem<TKey> {
        public TKey DataId { get; set; } = default!;
        public string Data { get; set; } = "";
    }

    public class NxOperationResult<TKey> {
        //保存時の競合でデータの分岐が発生した
        public bool DataBranched { get; set; } = false;
        // Validation
        public NxValidationErrorCode ValidationErrorCode { get; set; }
            = NxValidationErrorCode.None;

        // Operation
        public NxOperationErrorCode OperationErrorCode { get; set; }
            = NxOperationErrorCode.None;

        // 成功判定
        public bool Success =>
            ValidationErrorCode == NxValidationErrorCode.None &&
            OperationErrorCode == NxOperationErrorCode.None;

        // UI表示用
        public string Message { get; set; } = string.Empty;
        // ★ ページング制御用に持たせる情報
        public int PageIndex { get; set; } = 0;
        public int TotalCount { get; set; } = 0;      //  条件に合う総件数
        public int TotalPageCnt { get; set; } = 0;    // 総ページ数(件数ではない)
        // Save / Rename
        public TKey? NewID { get; set; }
        public string UpdateAt { get; set; } = string.Empty;

        // Delete
        public List<TKey> FailedIds { get; set; } = new();

        // Sync / Lock
        public LockStatus? LockStatus { get; set; }

        // 正本データ
        public Dictionary<string, object> RawData { get; set; } = new();

        // SyncAll / DataOpenLatest
        public DateTime RefreshedAt { get; set; }
        public List<SyncItem<TKey>> SyncItems { get; set; } = new();
    }
}