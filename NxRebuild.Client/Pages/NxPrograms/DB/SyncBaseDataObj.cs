// Copyright (c) 2026 Akino n-hatanaka
// Licensed under the Nexus Transformation License 1.0.
// See LICENSE file in the project root for full license information.

using Dapper;
using NxRebuild.Client.Pages.Auth;
using NxRebuild.shared;
using SQLitePCL;
using System.Data;
using System.Net;
using System.Net.Http.Json;
using static MudBlazor.CategoryTypes;

namespace NxRebuild.Client.Pages.NxPrograms.DB {

    public interface ISyncBaseDataObj<TKey> : IBaseDataObj<TKey> {
        HttpClient Http { get; set; }
        CustomAuthStateProvider Auth { get; set; }

        // ★ 分岐保存発生時に、元ID（SendID）側のアイテムを
        //   マネージャー側で再構築・復元させるための非同期コールバック。
        //   SyncBaseDataObj が Mgr の具象型に依存（相互参照）しないための受け口。
        Func<TKey, Task>? OnDataBranchedAsync { get; set; }
        Task<bool> ApplyServerRowAsync(Dictionary<string, object> raw);

    }


    //DataObjのラッパークラス。
    //サーバーとの同期機能を付与する。
    //UIからはインターフェース経由でaccessさせる。
    //オブジェクトの作成と削除はSyncマネージャークラスから行う。
    public abstract class SyncBaseDataObj<TKey> : ISyncBaseDataObj<TKey>, ISharedDataObj<TKey> {
        public BaseDataObj<TKey> _dataObj;

        protected BaseDataObj<TKey> DataObj { get => _dataObj; }

        public string UpdatedAtCol => _dataObj.UpdatedAtCol;
        public string LockedAtCol => _dataObj.LockedAtCol;
        public string LockedByCol => _dataObj.LockedByCol;
        public string TenantCodeCol => _dataObj.TenantCodeCol;
        public HttpClient Http { get; set; }
        public CustomAuthStateProvider Auth { get; set; }

        // ★ 分岐保存発生時のコールバック（SyncBaseDataObjMgr での生成時に配線される）
        public Func<TKey, Task>? OnDataBranchedAsync { get; set; }

        public abstract string ApiRoute { get; } //←派生先で設定する事。
        public Guid CurrUsrID {
            get => _dataObj.CurrUsrID;
            set => _dataObj.CurrUsrID = value;
        }

        public string ParentIDColName { get => _dataObj.ParentIDColName; }
        public TKey ParentID {
            get => _dataObj.ParentID;
            set => _dataObj.ParentID = value;
        }


        public IBaseDataObj<TKey>? ParentDataObj {
            get => _dataObj.ParentDataObj;
            set => _dataObj.ParentDataObj = value;
        }

        public List<(string, List<Dictionary<string, object?>>)> DetailTables {
            get => _dataObj.DetailTables;
            set => _dataObj.DetailTables = value;
        }
        protected void _Validate(OperationType operationType) => _dataObj._Validate(operationType);

        public SyncBaseDataObj() {
        }


        public IDbConnection DBcon {
            get => _dataObj.DBcon;
            set => _dataObj.DBcon = value;
        }

        public object SelfObjMgr {
            get => _dataObj.SelfObjMgr;
            set => _dataObj.SelfObjMgr = value;
        }

        public virtual NxLocationKind LocationKind => _dataObj.LocationKind;

        // DataObjのメソッドへのアクセスラッパー
        public void CreateWorkingMemory(Dictionary<string, object?> wirkingRaw)
                        => _dataObj.CreateWorkingMemory(wirkingRaw);
        public void CreateWorkingDetailTables(
                        List<(string, List<Dictionary<string, object?>>)> workingSubList)
                                        => _dataObj.CreateWorkingDetailTables(workingSubList);
        public string TblToJson() => _dataObj.TblToJson();

        public string TblToJson(TKey dataId, IDbTransaction transaction) => _dataObj.TblToJson(dataId, transaction);

        public Task<bool> JsonToTblAsync(string json, IDbTransaction transaction) => _dataObj.JsonToTblAsync(json, transaction);



        public TKey DataID {
            get => _dataObj.DataID;
            set => _dataObj.DataID = value;
        }

        public Dictionary<string, object?> PrimaryPKDict {
            get {
                if (_dataObj == null)
                    throw new Exception("PrimaryPKDict GET ERROR: _dataObj is null.");

                return _dataObj.PrimaryPKDict;
            }

            set {
                if (_dataObj == null)
                    throw new Exception("PrimaryPKDict SET ERROR: _dataObj is null.");

                if (value == null)
                    throw new Exception("PrimaryPKDict SET ERROR: value is null.");

                // ★ 部分更新を許可する
                var record = new Dictionary<string, object>();

                foreach (var pk in _dataObj._primaryTblPKList) {
                    if (value.ContainsKey(pk)) {
                        record[pk] = value[pk]!;
                    }
                    // value に無い PK は rawData の既存値を維持する
                }

                _dataObj._SetProperties(record);
            }

        }

        // ★ FK（Mgr から CreateNewDataObj / Initialize 時に渡される）。
        //   値の保持と _rawData への書き込みは内側の BaseDataObj が行うので、ここは委譲のみ
        public Dictionary<string, object?> ForeignKeys {
            get {
                if (_dataObj == null)
                    throw new Exception("ForeignKeys GET ERROR: _dataObj is null.");

                return _dataObj.ForeignKeys;
            }

            set {
                if (_dataObj == null)
                    throw new Exception("ForeignKeys SET ERROR: _dataObj is null.");

                _dataObj.ForeignKeys = value;
            }
        }


        public string DataName {

            get => _dataObj.DataName;
        }
        public NxDataType DataType {
            get => _dataObj.DataType;
            set => _dataObj.DataType = value;
        }

        public DateTime UpdatedAt {
            get => _dataObj.UpdatedAt;
        }
        public Guid LockerID {
            get => _dataObj.LockerID;
        }
        public DateTime LockedAt {
            get => _dataObj.LockedAt;
        }


        public Guid TenantCode {
            get => _dataObj.TenantCode;
            set => _dataObj.TenantCode = value;
        }

        public Dictionary<string, object> _rawData {
            get => _dataObj._rawData;
        }

        public string NameColName => _dataObj.NameColName;
        public string IdColName => _dataObj.IdColName;
        public string primaryTblName => _dataObj.primaryTblName;
        public string[] DetailTableList => _dataObj.DetailTableList;
        public string InfoTbl => _dataObj.InfoTbl;
        public string W_primaryTblName => _dataObj.W_primaryTblName;
        public string[] W_DetailTblList => _dataObj.W_DetailTblList;

        protected void ApplyWorkingToRaw(Dictionary<string, object?> workingRaw) => _dataObj.ApplyWorkingToRaw(workingRaw);


        // --- SaveAsync（同期保存） ---
        // ===============================================================
        // SyncBase の Save は「ローカル先行 → サーバー反映」理由
        // ===============================================================
        //
        // 【1. SyncBase は単一ユーザーであり、編集中はローカルDBが正史である】
        //   - SyncBase は他ユーザーとデータを共有しない。
        //   - よってローカルDBが唯一の正史（canonical timeline）となる。
        //   - サーバー側は正史のバックアップ／同期先に過ぎない。
        //
        // 【2. サーバーへ送る JSON は「ローカル正史の写像」である】
        //   - サーバーへ送信する JSON はローカルDBに書き込まれた内容を
        //     一度読み出して生成する。
        //   - つまりローカルDBが先に確定していないと正しい JSON が作れない。
        //   - この構造上、ローカル先行でなければ保存処理がが破綻する。
        //
        // 【3. ローカルトランザクションが長くても問題ない（単一ユーザー）】
        //   - SyncBase は単一ユーザーのため、ローカルDBのロック競合が発生しない。
        //   - ネットワーク待ちでトランザクションを開いたままでも UI が詰まらない。
        //   - 一般的な多ユーザーDBの制約を受けないため、ローカル先行が成立する。
        //
        // 【4. サーバー側の保存は「正史の投影更新」に過ぎない】
        //   - サーバー側はローカル正史の写像（projection timeline）。
        //   - サーバー保存が失敗した場合はローカル正史をロールバックすればよい。
        //   - 正史はローカルにあるため、サーバー失敗は致命傷にならない。（サーバー側が守られる
        //   - 次の同期でサーバー側を再構築できるため、データの整合性が保たれる。
        //
        // 【5. 結論：SyncBase の Save はローカル先行が唯一の正解】
        //   - ローカル正史を確定 → JSON 化 → サーバー反映。
        //   - サーバー失敗時はローカル正史をロールバック。
        //   - CRUDの因果が常に一貫し、保存の信頼性が最大化される。
        // ===============================================================
        public virtual async Task<NxOperationResult<TKey>> SaveAsync(
                                    Dictionary<string, object?> workingRaw,
                                    List<(string, List<Dictionary<string, object?>>)>? subTables = null) {
            bool conflictSaved = false;
            TKey sendId = default!;
            NxOperationResult<TKey>? op = null;

            // ★ 同期一時停止（PauseAsync）のスコープをブロック化し、
            //   コミットおよび一時停止解除の「後」にコールバック（オンデマンド同期等）を
            //   安全に実行できるようにする（Pause 枠内での SyncSlot 取得によるデッドロック防止）。
            {
                //SyncDataの一時停止
                using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

                using var tran = DBcon.BeginTransaction();

                try {

                    //仮ID採番の前に現在のID（新規なら最小値になっている）を取得しておく
                    sendId = _dataObj.DataID;

                    // ★ 新規ならローカル側で仮ID採番（サーバー側で上書きされる可能性あり）
                    var newID = _dataObj.EnsureIDForSave(tran);
                    _dataObj.DataID = newID;
                    workingRaw[IdColName] = newID;

                    // ★ 子テーブル（subTables）にも newID を反映
                    if (subTables != null) {
                        foreach (var (tblName, rows) in subTables) {
                            foreach (var row in rows) {
                                // 子テーブルの FK カラム名は親と同じ IdColName で OK
                                row[IdColName] = newID;
                            }
                        }
                    }


                    // 2. 【ワーク側ディテールの差分整理・削除】
                    // subTables != null の場合はワーク側明細を再構築用にクリア、
                    // subTables == null の場合は本テーブル側と比較して不要になったものをワーク側から削除
                    if (!await _dataObj._SyncAndDeleteWorkingDetailsAsync(subTables, tran)) {
                        tran.Rollback();
                        return new NxOperationResult<TKey> {
                            OperationErrorCode = NxOperationErrorCode.DbError,
                            Message = "ワーク側ディテールデータの整理に失敗しました"
                        };
                    }

                    // 3. 【ワークテーブルへの一括保存（メイン＋サブ）】
                    // ワークテーブルが存在しない場合はここで本テーブルに保存される（ワークテーブルと同じテーブル名の場合）
                    if (!await _dataObj.SaveWorkingAsync(workingRaw, subTables, tran)) {
                        tran.Rollback();
                        return new NxOperationResult<TKey> {
                            OperationErrorCode = NxOperationErrorCode.DbError,
                            Message = "ローカル保存に失敗しました"
                        };
                    }

                    // 4. 【本テーブル（正本）への保存・反映】
                    // ワークテーブルに確定した内容を、本番の本テーブル（_primaryTableName / _detailTableList）へ書き込む
                    // ただし、ワークテーブルが存在しない設計の場合（本テーブルと同じテーブル名）の場合は保存済なので実行しない
                    if (_dataObj.W_primaryTblName != _dataObj._primaryTableName) {

                        if (!await _dataObj.SaveQueryExec(tran)) {
                            tran.Rollback();
                            return new NxOperationResult<TKey> {
                                OperationErrorCode = NxOperationErrorCode.DbError,
                                Message = "本テーブルへの保存に失敗しました"
                            };
                        }
                    }

                    // =======================================================

                    // ★ サーバーへ送る JSON を生成（ワークに保存された最新状態から作成）
                    var postJson = _dataObj.TblToJson(newID, tran);

                    //クライアント側バリデーション
                    var validResult = _dataObj._Validate(OperationType.Save, postJson);

                    if (!validResult.Success) {
                        tran.Rollback();
                        return new NxOperationResult<TKey> {
                            ValidationErrorCode = validResult.ValidationErrorCode,
                            Message = validResult.Message
                        };
                    }

                    // ★ サーバーへ送信（HTTP POST）
                    var url = $"{ApiRoute}/Save/{sendId}";

                    HttpResponseMessage response;

                    response = await Http.PostAsJsonAsync(url, postJson);

                    if (!response.IsSuccessStatusCode) {
                        tran.Rollback();
                        if (response.StatusCode == HttpStatusCode.ServiceUnavailable) {
                            return new NxOperationResult<TKey> {
                                OperationErrorCode = NxOperationErrorCode.HttpError,
                                Message = "サーバーへ接続できません"
                            };
                        }

                        return new NxOperationResult<TKey> {
                            OperationErrorCode = NxOperationErrorCode.HttpError,
                            Message = $"HTTPエラー: {response.StatusCode}"
                        };
                    }

                    try {
                        // ★ 応答を読む（JSON パース）
                        op = await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>();
                    } catch (Exception ex) {
                        tran.Rollback();
                        Console.WriteLine("SyncBaseDataObj.SaveAsync RESPONSE PARSE ERROR:");
                        Console.WriteLine(ex.Message);
                        return new NxOperationResult<TKey> {
                            OperationErrorCode = NxOperationErrorCode.ResponseParseError,
                            Message = $"レスポンス解析エラー: {ex.Message}"
                        };
                    }

                    if (op == null) {
                        tran.Rollback();
                        return new NxOperationResult<TKey> {
                            OperationErrorCode = NxOperationErrorCode.Unknown,
                            Message = "サーバー応答が空です"
                        };
                    }

                    // API 側で拒否・エラーとなった場合はローカル正史をロールバックして応答を返す
                    if (!op.Success) {
                        tran.Rollback();
                        return op;
                    }

                    // ------------------------------------------------------
                    // 競合保存の判定
                    // ------------------------------------------------------
                    // API からのブランチ応答（op.DataBranched）に基づいて挙動を決定
                    bool isNewSave = EqualityComparer<TKey>.Default.Equals(sendId, default);
                    conflictSaved = !isNewSave && op.DataBranched;

                    if (conflictSaved) {
                        Console.WriteLine($"WORLDLINE BRANCHED : {sendId} -> {op.NewID}");
                    }

                    // ★ Working → Raw 反映（ローカル正史）
                    ApplyWorkingToRaw(workingRaw);

                    // ★ サーバー正史の RawData をローカルへ反映
                    //   ※ 分岐保存（conflictSaved == true）の場合、このオブジェクト自身は
                    //      「分岐後の新ID（op.NewID）」の正本として更新される。
                    //      元ID（sendId）側のアイテムは、この後のコールバック（OnDataBranchedAsync）で
                    //      マネージャー側に再構築・復元させる。
                    if (op.RawData != null) {
                        if (!EqualityComparer<TKey>.Default.Equals(newID, op.NewID)) {
                            await _UpdateDetailIDExec(newID, op.NewID, tran);
                        }

                        await UpdateRawDataToTbl(op.RawData, tran);

                        // =======================================================
                        // ★ 競合などでIDやデータが変わったため、ワーキングメモリを再構築
                        // =======================================================
                        await _dataObj._UpdatePropertiesFromTblAsync(tran); // DBの最新状態をオブジェクトに反映

                        _dataObj.CreateWorkingMemory(workingRaw);          // workingRaw を最新状態で再生成
                        if (subTables != null) {
                            _dataObj.CreateWorkingDetailTables(subTables); // subTables も最新状態で再生成
                        }
                    }

                    // ★ コミット（ローカル世界線の確定）
                    tran.Commit();

                } catch (Exception ex) {
                    Console.WriteLine("SyncBaseDataObj.SaveAsync ERROR:");
                    Console.WriteLine(ex.Message);
                    Console.WriteLine(ex.StackTrace);
                    tran.Rollback();
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.ServerException,
                        Message = $"SaveAsync failed: {ex.Message}"
                    };
                }

                // ★ サーバー正史のプロパティをオブジェクトに反映
                await _dataObj._UpdatePropertiesFromTblAsync();
            } // ← ここで using var _pause が Dispose され、同期一時停止が解除される

            // ★ 分岐保存が発生した場合、マネージャー側のコールバックを呼び出して
            //   元ID（sendId）のアイテムをローカルDB・オブジェクトリストへ作り直す。
            //   ※ 必ずトランザクション完了・Pause解除の後に呼ぶこと（SyncOnDemandAsync 等との競合回避）
            if (conflictSaved && OnDataBranchedAsync != null) {
                try {
                    await OnDataBranchedAsync(sendId);
                } catch (Exception ex) {
                    // 元IDの復元が失敗しても、保存自体は完了しているためログ出力のみに留める
                    Console.WriteLine($"OnWorldlineBranchedAsync ERROR (sendId={sendId}): {ex.Message}");
                }
            }

            // ★ 正常終了
            return new NxOperationResult<TKey> {
                RawData = op.RawData,
                NewID = op.NewID,
                UpdateAt = op.UpdateAt,
                DataBranched = conflictSaved,
            };
        }

        // ワークテーブルだけへの保存（正本・サーバーには触れない）
        public virtual Task<bool> SaveWorkingAsync(
                    Dictionary<string, object?> workingRaw,
                    List<(string TableName, List<Dictionary<string, object?>> Rows)>? subTables,
                    IDbTransaction tran)
                        => _dataObj.SaveWorkingAsync(workingRaw, subTables, tran);

        // 子テーブルの親IDを更新する。DELETEしないのでFKが壊れない。
        // 抽象化は子テーブルが1つの場合のみまで、それ以上はオーバーライドして
        // 子テーブルのアップデートを実装する
        protected virtual async Task _UpdateDetailIDExec(TKey oldID, TKey newID, IDbTransaction? tran)
            => await _dataObj._UpdateDetailIDExec(oldID, newID, tran);




        public async Task<NxOperationResult<TKey>> SetLockAsync() {
            //SyncDataの一時停止
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            // ① Auth から UserID と UserName を取得
            var authState = await Auth.GetAuthenticationStateAsync();
            var userName = authState.User.Identity?.Name;

            // ② ロック要求
            var req = new LockCommand<TKey> {
                DataId = this.DataID,
                doLock = true
            };

            var url = $"{ApiRoute}/SetLockStatus";

            HttpResponseMessage response;


            response = await Http.PostAsJsonAsync(url, req);

            if (!response.IsSuccessStatusCode) {
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable) {
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.HttpError,
                        Message = "サーバーへ接続できません"
                    };
                }

                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.HttpError,
                    Message = $"HTTPエラー: {response.StatusCode}"
                };
            }

            NxOperationResult<TKey>? op;

            try {
                // ★ 応答を読む（JSON パース）
                op = await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>();
            } catch (Exception ex) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ResponseParseError,
                    Message = $"レスポンス解析エラー: {ex.Message}"
                };
            }

            if (op == null) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.Unknown,
                    Message = "ロック情報が返されませんでした"
                };
            }

            // ③ UI 側のローカル状態を更新
            if (op.LockStatus != null) {
                try {
                    if (!await UpdateRawDataToTbl(new Dictionary<string, object> {
                                    { LockedAtCol, op.LockStatus.Locked_at },
                                    { LockedByCol, op.LockStatus.LockedByUserId }
                                    }, null)) {
                        return new NxOperationResult<TKey> {
                            OperationErrorCode = NxOperationErrorCode.DbError,
                            Message = "SetLockAsync:UpdateRawDataToTbl ERROR:ローカルDBの更新に失敗しました"
                        };
                    }
                } catch (Exception ex) {
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.DbError,
                        Message = $"SetLockAsync:UpdateRawDataToTbl ERROR:ローカルDB更新中に例外: {ex.Message}"
                    };
                }
            }

            // ④ サーバーが返した NxOperationResult をそのまま返す
            return op;
        }


        //保存時にロック情報を更新する。サーバー側の正本のロック情報を取得して、UI側のローカルに反映する。
        protected async Task<LockStatus> _ReWriteLockInfoAsync(IDbTransaction tran,
                                                        Guid? Locked_by,
                                                        DateTime? Locked_at)
                                        => await _dataObj._ReWriteLockInfoAsync(tran, Locked_by, Locked_at);

        public async Task<NxOperationResult<TKey>> SetUnLockAsync() {
            //SyncDataの一時停止
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            // ① Auth から UserID と UserName を取得
            var authState = await Auth.GetAuthenticationStateAsync();
            var userName = authState.User.Identity?.Name;

            // ② ロック解除要求
            var req = new LockCommand<TKey> {
                DataId = this.DataID,
                doLock = false
            };

            var url = $"{ApiRoute}/SetLockStatus";


            HttpResponseMessage response;

            response = await Http.PostAsJsonAsync(url, req);

            if (!response.IsSuccessStatusCode) {
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable) {
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.HttpError,
                        Message = "サーバーへ接続できません"
                    };
                }

                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.HttpError,
                    Message = $"HTTPエラー: {response.StatusCode}"
                };
            }

            NxOperationResult<TKey>? op;

            try {
                op = await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>();
            } catch (Exception ex) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ResponseParseError,
                    Message = $"レスポンス解析エラー: {ex.Message}"
                };
            }

            if (op == null) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.Unknown,
                    Message = "ロック解除情報が返されませんでした"
                };
            }

            // ③ UI 側のローカル状態を更新
            if (op.LockStatus != null) {
                try {
                    if (!await UpdateRawDataToTbl(new Dictionary<string, object> {
                                    { LockedAtCol, op.LockStatus.Locked_at },
                                    { LockedByCol, op.LockStatus.LockedByUserId }
                                    }, null)) {
                        return new NxOperationResult<TKey> {
                            OperationErrorCode = NxOperationErrorCode.DbError,
                            Message = "SetUnLockAsync:UpdateRawDataToTbl ERROR:ローカルDBの更新に失敗しました"
                        };
                    }
                } catch (Exception ex) {
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.DbError,
                        Message = $"SetUnLockAsync:UpdateRawDataToTbl ERROR:ローカルDB更新中に例外: {ex.Message}"
                    };
                }
            }

            return op;
        }


        public async Task<NxOperationResult<TKey>> DataOpenAsync() {
            //SyncDataの一時停止
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            // ① ローカルバリデーション
            var v = _dataObj._Validate(OperationType.LocalEdit);
            if (!v.Success) {
                return new NxOperationResult<TKey> {
                    ValidationErrorCode = v.ValidationErrorCode,
                    Message = v.Message
                };
            }

            HttpResponseMessage response;

            var apiUrl = $"{ApiRoute}/DataOpenLatest";

            response =
                await Http.PostAsJsonAsync(apiUrl, DataID);

            if (!response.IsSuccessStatusCode) {
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable) {
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.HttpError,
                        Message = "サーバーへ接続できません"
                    };
                }

                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.HttpError,
                    Message = $"HTTPエラー: {response.StatusCode}"
                };
            }


            NxOperationResult<TKey>? openResult = null;

            try {
                // ★ 応答を読む（JSON パース）
                openResult = await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>();
            } catch (Exception ex) {
                // ★ JSON パース失敗（サーバー側の異常応答）
                Console.WriteLine("DataOpenAsync RESPONSE PARSE ERROR:");
                Console.WriteLine(ex.Message);
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ResponseParseError,
                    Message = "応答の解析に失敗しました"
                };
            }

            if (openResult == null) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.Unknown,
                    Message = "ロック情報が取得できませんでした"
                };
            }

            var lockStatus = openResult.LockStatus
                ?? new LockStatus { HasError = true, ErrorMessage = "ロック情報が取得できませんでした" };

            // ③ API 側でエラーならロック情報だけ返す
            if (!openResult.Success)
                return new NxOperationResult<TKey> {
                    ValidationErrorCode = openResult.ValidationErrorCode,
                    OperationErrorCode = openResult.OperationErrorCode,
                    Message = openResult.Message,
                    LockStatus = lockStatus
                };

            // ⑤ 正本 JSON → DB へ反映（JsonToTbl）
            //    明細の削除後に失敗するとローカルの明細が空になるため、トランザクションで囲む
            var syncItem = openResult.SyncItems.FirstOrDefault();
            if (syncItem != null && !string.IsNullOrEmpty(syncItem.Data)) {
                using var tran = DBcon.BeginTransaction();
                try {
                    await _dataObj.JsonToTblAsync(syncItem.Data, tran);
                    tran.Commit();
                } catch (Exception ex) {
                    tran.Rollback();
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.DbError,
                        Message = $"最新データの反映に失敗しました: {ex.Message}",
                        LockStatus = lockStatus
                    };
                }
            }


            // ⑦ UI ローカルへロック情報を反映
            await _ReWriteLockInfoAsync(null, lockStatus.LockedByUserId, lockStatus.Locked_at);

            // ⑧ RawData を DB 正本で上書き
            await _dataObj._UpdatePropertiesFromTblAsync();

            // ⑥ 編集モードへ（DataOpen）
            var r = await _dataObj.DataOpenAsync();
            if (!r.Success) return new NxOperationResult<TKey> {
                OperationErrorCode = r.OperationErrorCode,
                Message = r.Message,
                LockStatus = lockStatus   // サーバー側は取得済みなので、必要なら呼び出し側で解除
            };

            // ⑨ NxOperationResult として返す（LockStatus を含む）
            return new NxOperationResult<TKey> {
                LockStatus = lockStatus,
                Message = "Data opened successfully"
            };
        }




        public async Task<NxOperationResult<TKey>> DataCloseAsync() {
            //SyncDataの一時停止
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            // ① Auth から UserID と UserName を取得
            var authState = await Auth.GetAuthenticationStateAsync();
            var userId = authState.User.FindFirst("sub")?.Value;
            var userName = authState.User.Identity?.Name;

            // ② ロック解除要求（Exists は UI が決めない）
            var req = new LockCommand<TKey> {
                DataId = this.DataID,
                doLock = false
            };

            var url = $"{ApiRoute}/SetLockStatus";

            HttpResponseMessage response;

            response = await Http.PostAsJsonAsync(url, req);

            if (!response.IsSuccessStatusCode) {
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable) {
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.HttpError,
                        Message = "サーバーへ接続できません"
                    };
                }

                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.HttpError,
                    Message = $"HTTPエラー: {response.StatusCode}"
                };
            }
            NxOperationResult<TKey>? op;

            try {
                // ★ 応答を読む（JSON パース）
                op = await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>();
            } catch (Exception ex) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ResponseParseError,
                    Message = $"レスポンス解析エラー: {ex.Message}"
                };
            }

            if (op == null) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.Unknown,
                    Message = "ロック解除情報が返されませんでした"
                };
            }

            var lockStatus = op.LockStatus;

            // ③ ロック解除失敗なら DataCloseAsync しない
            if (!op.Success || lockStatus == null || lockStatus.IsLocked || lockStatus.HasError) {
                return new NxOperationResult<TKey> {
                    ValidationErrorCode = op.ValidationErrorCode,
                    OperationErrorCode = op.OperationErrorCode,
                    Message = op.Message,
                    LockStatus = lockStatus
                };
            }

            try {
                // ④ ロック解除成功後に DataCloseAsync 実行（ローカルのロック情報も削除される）
                await _dataObj.DataCloseAsync(); //あとで同期されるのでエラーがあっても無視する。

                // ⑤ UIとDBのローカル状態を反映（MinValue は使わない）
                await _UpdatePropertiesFromTblAsync();
            } catch (Exception ex) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = $"DataCloseAsync failed: {ex.Message}",
                    LockStatus = lockStatus
                };
            }

            // ⑥ 正常終了
            return new NxOperationResult<TKey> {
                LockStatus = lockStatus,
                Message = "Data closed successfully"
            };
        }


        protected async Task<NxOperationResult<TKey>> PostForResultAsync<TBody>(string url, TBody body) {
            var response = await Http.PostAsJsonAsync(url, body);

            if (!response.IsSuccessStatusCode) {
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                    return new() { OperationErrorCode = NxOperationErrorCode.HttpError, Message = "サーバーへ接続できません" };
                try {   // 業務エラーは本文に入っている。読めなければ汎用エラーへ
                    var err = await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>();
                    if (err != null && !err.Success) return err;
                } catch { }
                return new() { OperationErrorCode = NxOperationErrorCode.HttpError, Message = $"HTTPエラー: {response.StatusCode}" };
            }
            try {
                return await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>()
                       ?? new() { OperationErrorCode = NxOperationErrorCode.Unknown, Message = "結果が返されませんでした" };
            } catch (Exception ex) {
                return new() { OperationErrorCode = NxOperationErrorCode.ResponseParseError, Message = $"レスポンス解析エラー: {ex.Message}" };
            }
        }

        public virtual async Task<NxOperationResult<TKey>> ReNameAsync(string newName) {
            //SyncDataの一時停止
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            // 1. バリデーション
            var v = _Validate(OperationType.Rename, newName);
            if (!v.Success)
                return v;

            // Sync世界線 → API呼び出し
            var url = $"{ApiRoute}/ReName/{DataID}";

            var op = await PostForResultAsync(url, newName);
            if (!op.Success) return op;

            // ★ API 側でエラーならそのまま返す
            if (!op.Success)
                return op;

            // 6. 正本を Baseに反映
            if (op.RawData != null) {
                try {
                    if (!await UpdateRawDataToTbl(op.RawData, null)) {
                        return new NxOperationResult<TKey> {
                            OperationErrorCode = NxOperationErrorCode.DbError,
                            Message = "ReNameAsync:UpdateRawDataToTbl ERROR:ローカルDBの更新に失敗しました"
                        };
                    }
                } catch (Exception ex) {
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.DbError,
                        Message = $"ReNameAsync:UpdateRawDataToTbl ERROR:ローカルDB更新中に例外: {ex.Message}"
                    };
                }
            }

            // ★ 正常終了
            return new NxOperationResult<TKey> {
                RawData = op.RawData,
                Message = "Rename completed"
            };
        }

        //ツリー構造上の親子関係を変更する。子の親IDを更新する。DELETEしないのでFKが壊れない。
        public virtual async Task<NxOperationResult<TKey>> ChangeParentAsync(TKey newParentId) {
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            var v = _Validate(OperationType.ChangeParent, newParentId?.ToString());
            if (!v.Success) return v;

            var op = await PostForResultAsync($"{ApiRoute}/ChangeParent/{DataID}", newParentId);
            if (!op.Success) return op;

            try {
                var item = op.SyncItems?.FirstOrDefault(x => EqualityComparer<TKey>.Default.Equals(x.DataId, DataID))
                                           ?? op.SyncItems?.FirstOrDefault();
                if (item != null && !string.IsNullOrEmpty(item.Data)) {                
                    var raw = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(item.Data);
                    if (raw == null || !await UpdateRawDataToTbl(raw, null))
                         return new() { OperationErrorCode = NxOperationErrorCode.DbError, Message = "ChangeParentAsync:ローカルDBの更新に失敗しました" };

                } else if (op.RawData is { Count: > 0 }) {
                    if (!await UpdateRawDataToTbl(op.RawData, null))
                        return new() { OperationErrorCode = NxOperationErrorCode.DbError, Message = "ChangeParentAsync:ローカルDBの更新に失敗しました" };
                }
            } catch (Exception ex) {
                return new() { OperationErrorCode = NxOperationErrorCode.DbError, Message = $"ChangeParentAsync:ローカルDB更新中に例外: {ex.Message}" };
            }
            return new() { RawData = op.RawData, Message = "ChangeParent completed" };
        }

        //何かしらの更新をした時にサーバーから返ってきたメタデータ（primaryTblName）を更新する際に使用する。
        //例えばRenameとか
        protected async Task<bool> UpdateRawDataToTbl(Dictionary<string, object> raw, IDbTransaction transaction) {
            raw = NxTypeMapper.ConvertRow(primaryTblName, raw);

            // ★ UPSERT 用のカラム構築
            var cols = new List<string>();
            var vals = new List<string>();
            var updates = new List<string>();

            foreach (var kv in raw) {
                cols.Add($@"""{kv.Key}""");
                vals.Add($@"@{kv.Key}");

                // 主キーは UPDATE しない
                if (kv.Key != IdColName) {
                    updates.Add($@"""{kv.Key}"" = EXCLUDED.""{kv.Key}""");
                }
            }

            var pkCols = _dataObj._primaryTblPKList;
            // ★ UPSERT SQL（DELETE を使わないので FK が壊れない）
            string sql = $@"
                                INSERT INTO ""{primaryTblName}""
                                ({string.Join(", ", cols)})
                                VALUES ({string.Join(", ", vals)})
                                ON CONFLICT ({string.Join(", ", pkCols.Select(c => $"\"{c}\""))})
                                DO UPDATE SET
                                    {string.Join(", ", updates)};
                            ";
            // 3. DynamicParameters に変換（Dapper が確実に扱える形）
            // DynamicParameters は Dapper が最も確実に扱えるパラメータ形式。
            // 内部的には：
            // パラメータ名をそのまま保持
            // 型をそのまま保持
            // SQLite の大文字小文字問題を回避
            // JsonElement を自動でプリミティブに変換
            // Dictionary の曖昧さを完全排除
            // 次のようにすることで確実にSQLを実行できるようになる。
            var param = new DynamicParameters();

            foreach (var kv in raw)
                param.Add(kv.Key, kv.Value);

            var rows = await DBcon.ExecuteAsync(sql, param, transaction);

            if (rows != 1) {
                Console.WriteLine($"BROKEN: UPSERT affected {rows} rows");
                return false;
            }

            // ★ UI の世界線を更新
            _SetProperties(raw);

            return true;
        }



        protected virtual async Task _UpdatePropertiesFromTblAsync()
                                    => await _dataObj._UpdatePropertiesFromTblAsync();

        public void _SetProperties(IDictionary<string, object?> record)
                                    => _dataObj._SetProperties(record);

        public virtual NxOperationResult<TKey> _Validate(OperationType op, string? validData = null)
                                                => _dataObj._Validate(op, validData);

        public virtual async Task<bool> _DeleteQueryExecAsync(IDbTransaction transaction, bool softDelete)
                                                => await _dataObj._DeleteQueryExecAsync(transaction, softDelete);

        public virtual async Task _UpdatePropertiesFromTblAsync(IDbTransaction tran = null)
                                => await _dataObj._UpdatePropertiesFromTblAsync(tran);
        public virtual async Task<NxOperationResult<TKey>> _CheckParentTargetAsync(TKey id, IDbTransaction tran)
                                        => await _dataObj._CheckParentTargetAsync(id, tran);
        public virtual async Task<bool> _ChangeParentQueryExecAsync(TKey id, IDbTransaction tran)
                                        => await _dataObj._ChangeParentQueryExecAsync(id, tran);

        public virtual async Task<bool> ApplyServerRowAsync(Dictionary<string, object> raw)
                                                => await UpdateRawDataToTbl(raw, null);

        //クライアント内でのDataObj間のデータコピー。
        //実装は具象クラスで行う。サーバーへの保存を忘れないように。
        public virtual async Task<NxOperationResult<TKey>> ReceiveExecAsync(object ReceiveData) {
            return new NxOperationResult<TKey> {
                OperationErrorCode = NxOperationErrorCode.None,
                FailedIds = new List<TKey>()
            };
        }

        //クライアントローカル内でデータのコピーを行う。
        //コピーするデータを作成する。
        //同期前の場合は先ず同期を行う
        public virtual async Task<object?> SendDataAsync() {
            try {
                if (DataType == NxDataType.Catalog) {
                    var url = $"{ApiRoute}/sync/{DateTime.MinValue:O}?ids={DataID}";

                    var response = await Http.GetAsync(url);

                    if (!response.IsSuccessStatusCode)
                        return null;

                    var syncResult =
                        await response.Content
                            .ReadFromJsonAsync<
                                NxOperationResult<TKey>>();

                    var item =
                        syncResult?.SyncItems?.FirstOrDefault();

                    if (item == null)
                        return null;

                    using var tran = DBcon.BeginTransaction();

                    await _dataObj.JsonToTblAsync(
                        item.Data,
                        tran);

                    tran.Commit();

                }

                return await _dataObj.SendDataAsync();
            } catch {
                return null;
            }
        }

    }
}