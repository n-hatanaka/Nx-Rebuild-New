// Copyright (c) 2026 Akino n-hatanaka
// Licensed under the Nexus Transformation License 1.0.
// See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Text;

namespace NxRebuild.shared {
    //------------------------------------------------------------------------
    // ロック状態設定リクエスト用 DTO(APIで使用）
    public class LockCommand<TKey> {
        public TKey DataId { get; set; }
        public bool doLock { get; set; } = false;   // true=ロック, false=アンロック
    }

    // ツリー構造上の親子関係を変更するリクエスト用 DTO
    public class ChangeParentCommand<TKey> {
        public List<TKey> DataIds { get; set; } = new();
        public TKey NewParentId { get; set; } = default!;
    }

    public enum LockResult {
        Success,        // ロック確保成功
        LockedByOther,  // 他人がロック中
        RecordNone,     // レコード無し（新規扱い）
        DbError         // DBエラー
    }

    public class LockStatus
    {       

        // ---- DBの生データ（正本） ----
        public bool Exists { get; set; } = false;
        public Guid? LockedByUserId { get; set; } = Guid.Empty;
        public string? LockedByUserName { get; set; } = "";
        public DateTime? Locked_at { get; set; } = null;
        public DateTime? Update_at { get; set; } = null;

        private TimeSpan _lockTimeOutLimit = TimeSpan.Zero;
        public TimeSpan LockTimeOutLimit {
            get => _lockTimeOutLimit == TimeSpan.Zero
                ? TimeSpan.FromMinutes(10)// ロックタイムアウト時間（デフォルト10分） }
                : _lockTimeOutLimit;

            set => _lockTimeOutLimit = value;
        }

        // ---- 判定に必要な外部情報ロック情報更新を要求したユーザーID ----
        public Guid lockReqUsr { get; set; } = Guid.Empty;

        // ---- 判定ロジック（計算プロパティ） ----

        public bool IsTimeValid =>
            Locked_at != null &&
            (DateTime.UtcNow - Locked_at.Value).TotalSeconds < LockTimeOutLimit.TotalSeconds;

        // 自分がロックしたかどうか
        public bool IsMine =>
            LockedByUserId != null &&
            LockedByUserId == lockReqUsr;

        // 編集可能判定（他人ロックなら不可）
        public bool CanEdit =>
            !IsLockedForEdit;   // 他人ロックでなければ編集可

        // 編集時ロック判定（他人ロック → 編集不可）
        public bool IsLockedForEdit =>
            IsTimeValid && !IsMine;

        // 保存可能判定（自分ロック or RecordNone）
        public bool CanSave =>
            Exists == false ||      // RecordNone → 保存可（新規作成）
            (IsTimeValid && IsMine); // 自分ロック → 保存可

        // 旧IsLocked互換（他人ロックを示す）
        public bool IsLocked =>
            IsLockedForEdit;

        // ---- LockResult をロジックで返す（計算プロパティ） ----
        public LockResult Result {
            get {
                if (HasError)
                    return LockResult.DbError;

                if (!Exists)
                    return LockResult.RecordNone;

                if (IsLockedForEdit)
                    return LockResult.LockedByOther;

                return LockResult.Success;
            }
        }

        // ---- 例外系 ----
        public bool HasError { get; set; } = false;
        public string? ErrorMessage { get; set; } = "";
    }

      public class DataOpenResult {
        public bool HasError { get; set; }
        public string ErrorMessage { get; set; }
        public LockStatus LockStatus { get; set; }
        public string Json { get; set; }   // TblToJson の結果
      }
}
