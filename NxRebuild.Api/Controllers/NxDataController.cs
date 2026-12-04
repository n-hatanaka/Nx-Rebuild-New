using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using Npgsql;
using NxRebuild.Api.Models;
using NxRebuild.Api.Schema;
using NxRebuild.shared;
using System.Data;
using System.Diagnostics.Contracts;
using System.Net.Sockets;
using System.Text.Json;
using static Npgsql.EntityFrameworkCore.PostgreSQL.Query.Expressions.Internal.PgTableValuedFunctionExpression;

namespace NxRebuild.Api.Controllers {

    //-------------------------------------------------------------------------
    [Authorize]//継承先のすべてのコントローラーを自動的に「ログイン必須」にする（継承先では書かなくていい）
    public abstract class NxDataController<T, TKey> : ControllerBase where T : BaseDataObj<TKey>, new() {
        private readonly string _connectionString;

        // このリクエスト専用の接続
        protected NpgsqlConnection _db;
        protected readonly UserManager<ApplicationUser> _userMgr;
        //次の四つのメンバは初期化時にハードコード
        protected string _primaryTableName;//メタデータのテーブル名
        protected string _nameColName; //テーブルのデータ名カラムのカラム名
        protected string _idColName;//テーブルのIDカラムのカラム名
        protected string[] _priTblPkColList; //テーブルのPKカラムのカラム名リスト
        protected string _parentIdCol; //テーブルの親IDカラムのカラム名
        protected string _tenantCodeCol;
        protected string _updatedAtCol;
        protected string _lockedAtCol;
        protected string _lockedByCol;
        protected string _dataTypeCol;

        protected Guid _tenantCode;//テナントコード
        protected ApplicationUser _user;
        protected Guid? _userID;
        protected string _usertenant_code;
        protected IsrvBaseDataObjMgr<T, TKey> _dataObjMgr;
        protected readonly IDatabaseSchemaProvider _schemaProvider;
        public NxDataController(IConfiguration config,
                                UserManager<ApplicationUser> userManager,
                                IDatabaseSchemaProvider schemaProvider) {
            _connectionString = config.GetConnectionString("DefaultConnection");
            _userMgr = userManager;
            _schemaProvider = schemaProvider;

            var meta = NxObjsMetaReader.Read(typeof(T));
            if (meta == null)
                throw new Exception($"NxObjsMetaDataAttribute が {typeof(T).Name} に設定されていません。");

            _primaryTableName = meta.PrimaryTable;
            _nameColName = meta.NameCol;
            _tenantCodeCol = meta.TenantCodeCol;
            _updatedAtCol = meta.UpdatedAtCol;
            _lockedAtCol = meta.LockedAtCol;
            _lockedByCol = meta.LockedByCol;

            _idColName = meta.IdCol;
            _parentIdCol = meta.ParentIDCol;
            _priTblPkColList = meta.PriTblPKColList;
            _dataTypeCol = meta.DataTypeCol;
            
        }

        protected NpgsqlConnection CreateConnection() {
            return new NpgsqlConnection(_connectionString);
        }

        protected async Task InitializeNxApi() {
            var iScmp = await NxSchemaCache.GetAsync(_schemaProvider);
            NxTypeMapper.Set(iScmp);   // 参照の差し替えだけ
        }

        protected async Task SetUserInfo() {
            _user = await _userMgr.GetUserAsync(User);

            if (_user == null) {
                _userID = Guid.Empty;
                _tenantCode = Guid.Empty;
                return;
            }

            // IdentityUser.Id は string なので Guid に変換する
            _userID = Guid.TryParse(_user.Id, out var uid) ? uid : Guid.Empty;
            _tenantCode = Guid.TryParse(_user.TenantCode, out var tc) ? tc : Guid.Empty;
        }



        // ★ このリクエスト用の接続を用意して _db にセット
        protected void EnsureConnection() {
            if (_db == null) {
                _db = CreateConnection();
                _db.Open();
                HttpContext.Response.RegisterForDispose(_db);   // リクエスト終了時に Dispose(=プールへ返却)
            }
        }

        //Httpエンドポイントで必ず呼び出す事。
        protected virtual async Task CreateObjMgrAsync(RecordQuery query) {
            await SetUserInfo();
            EnsureConnection();

            Guid uid = (_userID == null || _userID == Guid.Empty)
                ? Guid.Empty
                : _userID.Value;

            await InitializeNxApi();

            _dataObjMgr = CreateMgrInstance(uid);
            await _dataObjMgr.InitializeAsync(query);
        }

        protected abstract IsrvBaseDataObjMgr<T, TKey> CreateMgrInstance(Guid userId);

        //同期完了までにクライアントにデータの存在を知らせるためのカタログ情報を返す
        //カタログに含める情報はPK、データ名、親ID、データタイプの最小情報の軽いプリロードで
        //クライアントをスタンバイ状態に出来る。
        // 継承先でカタログに追加の列を返したい場合は AddCatalogColumns をオーバーライドする
        [HttpGet("catalog")]
        public virtual async Task<IActionResult> Catalog(
                                                [FromQuery] RecordQuery? query = null,
                                                [FromQuery] string? ids = null) {
            try {
                var q = query ?? new RecordQuery();

                if (!string.IsNullOrWhiteSpace(ids)) {
                    var keyType =
                        Nullable.GetUnderlyingType(typeof(TKey))
                        ?? typeof(TKey);

                    foreach (var s in ids.Split(',',
                             StringSplitOptions.RemoveEmptyEntries |
                             StringSplitOptions.TrimEntries)) {
                        object key = keyType == typeof(Guid)
                            ? Guid.Parse(s)
                            : Convert.ChangeType(
                                s,
                                keyType,
                                System.Globalization.CultureInfo.InvariantCulture);

                        q.TargetIds.Add(key);
                    }
                }

                await CreateObjMgrAsync(q);

                var rows = new List<Dictionary<string, object?>>();

                foreach (var obj in _dataObjMgr.DataList) {
                    var row = new Dictionary<string, object?>();

                    foreach (var pkCol in _priTblPkColList) {
                        if (((BaseDataObj<TKey>)obj)._rawData
                                .TryGetValue(pkCol, out var pkVal)) {
                            row[pkCol] = pkVal;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(_parentIdCol))
                        row[_parentIdCol] = obj.ParentID;

                    if (!string.IsNullOrWhiteSpace(_nameColName))
                        row[_nameColName] = obj.DataName;

                    if (!string.IsNullOrWhiteSpace(_dataTypeCol))
                        row[_dataTypeCol] = obj.DataType;

                    if (!string.IsNullOrWhiteSpace(_lockedAtCol))
                        row[_lockedAtCol] = obj.LockedAt;

                    if (!string.IsNullOrWhiteSpace(_updatedAtCol))
                        row[_updatedAtCol] = obj.UpdatedAt;



                    // 追加のカタログ列を継承先で返す場合は AddCatalogColumns をオーバーライドする
                    AddCatalogColumns(obj, row);

                    rows.Add(row);
                }

                return Ok(rows);
            } catch (Exception ex) {
                return BadRequest(new {
                    Message = ex.Message
                });
            }
        }

        // =======================================================
        // 継承先でカタログに追加の列を返したい場合はこのメソッド
        // をオーバーライドする
        // ======================================================
        protected virtual void AddCatalogColumns(
                                    IBaseDataObj<TKey> obj,
                                    Dictionary<string, object?> row) {
        }


        [HttpGet("sync/{refreshedAt}")]
        public virtual async Task<IActionResult> SyncAll(
            DateTime refreshedAt, 
            [FromQuery] RecordQuery? query = null,
            [FromQuery] string? ids = null) 
        {
            try {
                var syncedAt = DateTime.UtcNow;   
                
                // query が渡されていない場合は新規インスタンスを作成
                var q = query ?? new RecordQuery();

                if (!string.IsNullOrWhiteSpace(ids)) {
                    var keyType = Nullable.GetUnderlyingType(typeof(TKey)) ?? typeof(TKey);
                    foreach (var s in ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
                        object key = keyType == typeof(Guid)
                            ? Guid.Parse(s)
                            : Convert.ChangeType(s, keyType, System.Globalization.CultureInfo.InvariantCulture);
                        q.TargetIds.Add(key);
                    }
                }

                // ★ Recordクエリの条件（And/Or/TargetIds/Keyword）が空かどうかを判定
                bool hasCustomQuery = q.And.Count > 0 || q.Or.Count > 0 || q.TargetIds.Count > 0 || !string.IsNullOrEmpty(q.Keyword);
        
                if (!hasCustomQuery && refreshedAt > DateTime.MinValue) {
                    // Recordクエリが空なので、refreshedAt による差分同期条件を有効化する
                    q.Or.Add(new Condition {
                        Column = _updatedAtCol,
                        Operator = ">=",
                        Value = refreshedAt
                    });
        
                    q.Or.Add(new Condition {
                        Column = _lockedAtCol,
                        Operator = ">=",
                        Value = refreshedAt
                    });

                }
        
                // DataObjMgr を生成（ここで q が渡され、DBから条件に合ったデータおよび TotalCount が取得される）
                await CreateObjMgrAsync(q);
                var mgr = _dataObjMgr;
        
                var items = new List<SyncItem<TKey>>();
        
                foreach (var obj in mgr.DataList) {
                    // 差分同期モードのときのみ、古いものをスキップ
                    if (!hasCustomQuery && refreshedAt != DateTime.MinValue) {
                        if (obj.UpdatedAt < refreshedAt && obj.LockedAt < refreshedAt) {
                            continue;
                        }
                    }
        
                    string json;
                    try {
                        json = obj.TblToJson();
                        if (json == null)
                            continue;
                    } catch (Exception ex) {
                        return BadRequest(new NxOperationResult<TKey> {
                            OperationErrorCode = NxOperationErrorCode.ServerException,
                            Message = $"TblToJson failed: {ex.Message}"
                        });
                    }
        
                    items.Add(new SyncItem<TKey> {
                        DataId = obj.DataID,
                        Data = json
                    });
                }

                int totalCount = q.TotalCount > 0 ? q.TotalCount : 0;
                int totalPages = q.PageSize > 0
                    ? (int)Math.Ceiling(totalCount / (double)q.PageSize)
                    : (totalCount > 0 ? 1 : 0);

                return Ok(new NxOperationResult<TKey> {
                    SyncItems = items,
                    RefreshedAt = syncedAt.AddSeconds(-10),
                    Message = "Sync completed",
                    PageIndex = q.PageIndex,
                    TotalCount = totalCount,
                    TotalPageCnt = totalPages
                });
            } catch (Exception ex) {
                return BadRequest(new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = $"SyncAll failed: {ex.Message}"
                });
            }
        }



        [HttpPost("SetLockStatus")]
        public virtual async Task<IActionResult> SetLockStatus([FromBody] LockCommand<TKey> req) {

            try {
                var q = new RecordQuery();
                q.TargetIds = new List<object> { req.DataId };

                await CreateObjMgrAsync(q);

                // ① 対象データ取得
                var dataObj = (BaseDataObj<TKey>)_dataObjMgr.Get(req.DataId);

                if (dataObj == null)
                    return BadRequest(new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.ServerException,
                        Message = $"Data not found: {req.DataId}"
                    });

                // ② ロック要求（セット）
                LockStatus lockStatus;

                try {
                    if (req.doLock)
                        lockStatus = await dataObj._SetLockAsync();     // ← ここで例外が起こる可能性あり
                    else
                        lockStatus = await dataObj._SetUnLockAsync();   // ← ここで例外が起こる可能性あり
                } catch (Exception ex) {
                    // ★ ロック処理中の例外を NxOperationResult に包んで返す
                    return BadRequest(new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.ServerException,
                        Message = $"Lock operation failed: {ex.Message}"
                    });
                }

                // ③ 結果返却（LockStatus を NxOperationResult に包む）
                return Ok(new NxOperationResult<TKey> {
                    LockStatus = lockStatus,
                    Message = lockStatus.ErrorMessage,
                    // ValidationErrorCode は使わない（ロックは業務ロジックではない）
                    OperationErrorCode = lockStatus.HasError
                        ? NxOperationErrorCode.ServerException
                        : NxOperationErrorCode.None
                });
            } catch (Exception ex) {
                // ★ CreateObjMgrAsync やその他の例外を NxOperationResult に包んで返す
                return BadRequest(new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = $"SetLockStatus failed: {ex.Message}"
                });
            }
        }



        [HttpPost("Delete")]
        public virtual async Task<IActionResult> Delete(
                                        [FromBody] List<TKey> dataLst,
                                        [FromQuery] bool softDelete = false) {
            try {
                var q = new RecordQuery();
                q.TargetIds = dataLst.Cast<object>().ToList(); ;   // ★ IDリストを世界線にセット

                await CreateObjMgrAsync(q);

                var failedIds = new List<TKey>();
                NxOperationResult<TKey>? firstFailure = null;

                void Fail(TKey id, NxValidationErrorCode v, NxOperationErrorCode o, string msg) {
                    if (v == NxValidationErrorCode.None && o == NxOperationErrorCode.None)
                        o = NxOperationErrorCode.Unknown;           // 全件失敗のとき必ずエラーとして見えるように
                    failedIds.Add(id);
                    firstFailure ??= new NxOperationResult<TKey> { ValidationErrorCode = v, OperationErrorCode = o, Message = msg };
                }

                foreach (var dataId in dataLst) {
                    try {
                        //  DataObj を取得
                        var dataObj = (BaseDataObj<TKey>)_dataObjMgr.Get(dataId);

                        if (dataObj == null) {
                            failedIds.Add(dataId);
                            Fail(dataId, NxValidationErrorCode.None, NxOperationErrorCode.Unknown, "対象が見つかりません"); continue; ;
                        }

                        //  _Validate
                        var v = dataObj._Validate(OperationType.Delete);
                        if (!v.Success) {
                            failedIds.Add(dataId);
                            Fail(dataId, v.ValidationErrorCode, NxOperationErrorCode.None, v.Message); continue; ;
                        }

                        //  ロック要求（冪等性保証）
                        var lockst = await dataObj._SetLockAsync();

                        //　ロック確認
                        if (!lockst.CanEdit || lockst.Result != LockResult.Success) {
                            failedIds.Add(dataId);
                            Fail(dataId, NxValidationErrorCode.LockedByOther, NxOperationErrorCode.None, "他のユーザーが編集中です"); continue; ;
                        }

                        NxOperationResult<TKey> deleted;

                        using (var tran = _db.BeginTransaction()) {   // 未コミットのまま抜ければ自動ロールバック
                            deleted = await DeleteInTranAsync(dataObj, dataId, softDelete, tran);
                            if (deleted.Success) tran.Commit();
                        }   // ← ここでトランザクションが必ず終わる（例外でもここを通る）

                        if (!deleted.Success) {
                            // ロック解除（失敗時は必ず）
                            await dataObj._SetUnLockAsync();

                            failedIds.Add(dataObj.DataID);

                            Fail(dataObj.DataID, deleted.ValidationErrorCode, deleted.OperationErrorCode, deleted.Message); continue;
                        }

                        // 削除成功したらレコードは存在しないかソフトデリートでもロック解除は必要ない
                    } catch (Exception ex) {
                        // ★ 個別データの削除処理で例外が起きた場合
                        failedIds.Add(dataId);

                        // ロックが残っている可能性があるので安全に解除を試みる
                        try {
                            var dataObj = (BaseDataObj<TKey>)_dataObjMgr.Get(dataId);
                            if (dataObj != null)
                                await dataObj._SetUnLockAsync();
                        } catch { /* ロック解除失敗は無視 */ }

                        // 続行（他の ID の削除は続ける）
                        Fail(dataId, NxValidationErrorCode.None, NxOperationErrorCode.ServerException, ex.Message); continue;
                    }
                }

                // ★ NxOperationResult に変換して返す
                bool allFailed = failedIds.Count > 0 && failedIds.Count == dataLst.Count;
                return Ok(new NxOperationResult<TKey> {
                    FailedIds = failedIds,
                    ValidationErrorCode = allFailed ? firstFailure!.ValidationErrorCode : NxValidationErrorCode.None,
                    OperationErrorCode = allFailed ? firstFailure!.OperationErrorCode : NxOperationErrorCode.None,
                    Message = failedIds.Count == 0 ? "Deleted" : (firstFailure?.Message ?? "Some items failed")
                });
            } catch (Exception ex) {
                // ★ Delete 全体の例外（CreateObjMgrAsync や内部例外）
                return BadRequest(new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = $"Delete failed: {ex.Message}"
                });
            }
        }

        protected virtual async Task<NxOperationResult<TKey>> DeleteInTranAsync(
        BaseDataObj<TKey> dataObj, TKey dataId, bool softDelete, IDbTransaction tran) {

            var before = await BeforeDeleteProcess(dataObj, tran);
            if (!before.Success) return before;

            var del = await _dataObjMgr.DeleteDataAsync(
                                        new List<TKey> { dataObj.DataID }, softDelete, tran);

            if (del.FailedIds.Count != 0)
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.DbError,
                    Message = del.Message,
                    FailedIds = del.FailedIds
                };

            var after = await AfterDeleteProcess(dataId, tran);
            return after;
        }

        // =======================================================
        // 保存の前後に追加処理を行いたい場合は継承先で
        // BeforeSaveProcess / AfterSaveProcess をオーバーライドする
        // =======================================================
        protected virtual Task<NxOperationResult<TKey>> BeforeDeleteProcess(
                                                IBaseDataObj<TKey> obj,
                                                IDbTransaction tran) {


            return Task.FromResult(new NxOperationResult<TKey> {
                OperationErrorCode = NxOperationErrorCode.None,
                ValidationErrorCode = NxValidationErrorCode.None
            });
        }

        protected virtual Task<NxOperationResult<TKey>> AfterDeleteProcess(
                                                TKey DataID,
                                                IDbTransaction tran) {

            return Task.FromResult(new NxOperationResult<TKey> {
                OperationErrorCode = NxOperationErrorCode.None,
                ValidationErrorCode = NxValidationErrorCode.None
            });
        }


        [HttpPost("DataOpenLatest")]
        public async Task<IActionResult> DataOpenLatest([FromBody] TKey dataId) {
            try {
                var q = new RecordQuery();
                q.TargetIds = new List<object> { dataId ?? default };

                await CreateObjMgrAsync(q);

                // ① 正本世界線のロック状態を取得
                var DataObj = (BaseDataObj<TKey>)_dataObjMgr.Get(dataId);

                if (DataObj == null) {
                    return BadRequest(new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.ServerException,
                        Message = $"Data not found: {dataId}"
                    });
                }

                LockStatus lockst;

                try {
                    lockst = await DataObj._SetLockAsync();   // ← ここで例外が起こる可能性あり
                } catch (Exception ex) {
                    return BadRequest(new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.ServerException,
                        Message = $"Lock failed: {ex.Message}"
                    });
                }

                // ② レコード無し（RecordNone）なら新規扱い
                if (!lockst.Exists) {
                    return Ok(new NxOperationResult<TKey> {
                        LockStatus = lockst,
                        Message = "Record does not exist (new data)",
                        RawData = null
                    });
                }

                // ③ 編集不可（他人ロック）なら JSON は返さない
                //    業務上の失敗なので Ok + エラーコードで返す（クライアントが LockStatus を読めるように）
                if ((!lockst.CanEdit || lockst.Result != LockResult.Success)) {
                    return Ok(new NxOperationResult<TKey> {
                        ValidationErrorCode = NxValidationErrorCode.LockedByOther,
                        Message = lockst.ErrorMessage,
                        LockStatus = lockst,
                        RawData = null
                    });
                }

                // ④ 編集可能 → 最新状態の JSON を返す
                string json;

                try {
                    // Base世界線の正本を TblToJson で取得
                    var dataObj = _dataObjMgr.Get(dataId);   // DataObj 管理構造に合わせて
                    json = dataObj.TblToJson(dataId, null);  // ← ここで例外が起こる可能性あり
                } catch (Exception ex) {
                    return BadRequest(new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.ServerException,
                        Message = $"TblToJson failed: {ex.Message}",
                        LockStatus = lockst
                    });
                }

                // ★ 正本 JSON は SyncItems（1件）で返す。一括同期と同じ形
                return Ok(new NxOperationResult<TKey> {
                    LockStatus = lockst,
                    Message = "Data opened successfully",
                    SyncItems = new List<SyncItem<TKey>> {
                        new SyncItem<TKey> { DataId = dataId, Data = json }
                    }
                });
            } catch (Exception ex) {
                // ★ CreateObjMgrAsync やその他の例外を NxOperationResult に包んで返す
                return BadRequest(new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = $"DataOpenLatest failed: {ex.Message}"
                });
            }
        }

        // =======================================================
        // サーバー側保存処理を行う
        // Nxでは複数ユーザーによる単一データに対する同時編集を許可しないため、
        // 他ユーザーによる同時書き込み・ロック競合が発生しません。
        // そのため保存処理中にトランザクションが詰まる要因が存在しません。
        // よって保存後の処理は一本のトランザクションで安全に完結させることができます。
        //
        // protected virtual Task<bool> BeforeSaveProcess
        // protected virtual Task<bool> AfterSaveProcess
        // の二つのメソッドをオーバーライドすることで、保存前後の追加処理を実装できます。
        // この中でトランザクションを使用する場合は、引数の tran を使用してください。
        // =======================================================
        [HttpPost("Save/{dataId}")]
        public virtual async Task<IActionResult> SaveAsync(TKey? dataId, [FromBody] string ReceiveJson) {
            var q = new RecordQuery();
            q.TargetIds = new List<object> { dataId ?? default };

            await CreateObjMgrAsync(q);

            // 既存 or 新規オブジェクト取得
            var obj = (BaseDataObj<TKey>)(_dataObjMgr.Get(dataId)
                      ?? _dataObjMgr.CreateNewDataObj(default));

            // _Validate を通す
            var v = obj._Validate(OperationType.Save, ReceiveJson);

            if (!v.Success)
                return BadRequest(v);

            //var lockst = await obj._SetLockAsync();
            //if (!lockst.CanSave) {
            //    return BadRequest(new NxOperationResult<TKey> {
            //        OperationErrorCode = NxOperationErrorCode.ServerException,
            //        Message = "Lock failed"
            //    });
            //}


            // ------------------------------------------------------
            // 競合検出フラグ
            //
            // Nxでは編集内容を失わせない。
            // 保存時に他ユーザーによる更新を検出した場合は
            // 別データとして新規データ化する。
            // ------------------------------------------------------
            bool conflictDetected = false;

            var lockst = await obj._SetLockAsync();

            if (!lockst.CanSave) {
                conflictDetected = true;
            }


            using var tran = _db.BeginTransaction();

            var SaveJson = ReceiveJson;

            // ★ JSON を Dictionary に変換
            var workingRaw = JsonSerializer.Deserialize<List<TableJson>>(SaveJson);

            var Table = workingRaw.First(t => t.Table == this._primaryTableName);

            try {
                var Row = Table.Rows.First();

                //Guidだった場合は新規採番を行わないようにクライアントで生成されたIDを持たせる
                if (typeof(TKey) == typeof(Guid)) {
                    obj.DataID = (TKey)(object)Guid.Parse(Row[obj.IdColName].ToString()!);
                }

                // ------------------------------------------------------
                // 新規保存または競合保存時は新規採番
                //
                // 競合時は既存データを上書きせず、
                // 別世界線として保存する。
                // ------------------------------------------------------
                if (
                    conflictDetected ||
                    EqualityComparer<TKey>.Default.Equals(obj.DataID, default)
                ) {
                    var realID = EnsureIDForSave(obj, tran);

                    obj.DataID = realID;

                    // 親テーブル
                    Row[obj.IdColName] = realID;

                    // 子テーブルFK更新
                    foreach (var tbl in workingRaw.Where(t => t.Table != this._primaryTableName)) {
                        foreach (var row in tbl.Rows) {
                            row[obj.IdColName] = realID;
                        }
                    }
                }

                // テナントは認証済みの値を全テーブル・全行に強制（新規/既存、int/Guid 共通）
                foreach (var tbl in workingRaw)
                    foreach (var row in tbl.Rows)
                        row[_tenantCodeCol] = _tenantCode;


                if (!await obj._DeleteDetailQueryExecAsync(tran)) {
                    tran.Rollback();
                    return BadRequest(new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.DbError,
                        Message = "既存データの削除に失敗しました"
                    });
                }

                // テーブル書き込み前フック
                var beforeSaveResult = await BeforeSaveProcess(obj, workingRaw, tran);
                if (!beforeSaveResult.Success) {
                    tran.Rollback();
                    return BadRequest(beforeSaveResult);
                }

                var UpdateAtsrv = DateTime.UtcNow;//.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
                Row[_updatedAtCol] = UpdateAtsrv;
                SaveJson = JsonSerializer.Serialize(workingRaw);

                // 保存処理へ
                if (!await obj.JsonToTblAsync(SaveJson, tran)) {
                    tran.Rollback();
                    return BadRequest(new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.DbError,
                        Message = "JsonToTbl failed"
                    });
                }

                // ★ ロック情報が JSON で更新されてしまうので再設定
                lockst = await obj._ReWriteLockInfoAsync(tran, null, null);   // DBへ書いて延命
                
                if (lockst.HasError || lockst.IsLocked) {
                    tran.Rollback();
                    return BadRequest(new NxOperationResult<TKey> {
                        ValidationErrorCode = NxValidationErrorCode.LockedByOther,
                        LockStatus = lockst,
                        Message = "ロックの更新に失敗しました"
                    });
                }

                // ★ テーブル書き込み後フック
                var afterSaveResult = await AfterSaveProcess(obj, workingRaw, tran);
                if (!afterSaveResult.Success) {
                    tran.Rollback();
                    return BadRequest(afterSaveResult);
                }

                tran.Commit();

                // ★ DB → オブジェクトへ最新値を反映
                await obj._UpdatePropertiesFromTblAsync();

                return Ok(new NxOperationResult<TKey> {
                    RawData = obj._rawData,
                    NewID = obj.DataID,
                    UpdateAt = obj.UpdatedAt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                    DataBranched = conflictDetected,
                    Message = conflictDetected
                        ? "Conflict detected. Saved as new data."
                        : "Save completed"
                });
            } catch (Exception ex) {
                tran.Rollback();
                return BadRequest(new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = ex.Message
                });
            }
        }


        // =======================================================
        // 保存の前後に追加処理を行いたい場合は継承先で
        // BeforeSaveProcess / AfterSaveProcess をオーバーライドする
        // =======================================================
        protected virtual Task<NxOperationResult<TKey>> BeforeSaveProcess(
                                                IBaseDataObj<TKey> obj,
                                                List<TableJson> workingRaw,
                                                IDbTransaction tran) {


            return Task.FromResult(new NxOperationResult<TKey> {
                OperationErrorCode = NxOperationErrorCode.None,
                ValidationErrorCode = NxValidationErrorCode.None
            });
        }

        protected virtual Task<NxOperationResult<TKey>> AfterSaveProcess(
                                                IBaseDataObj<TKey> obj,
                                                List<TableJson> workingRaw,
                                                IDbTransaction tran) {


            return Task.FromResult(new NxOperationResult<TKey> {
                OperationErrorCode = NxOperationErrorCode.None,
                ValidationErrorCode = NxValidationErrorCode.None
            });
        }


        // =======================================================
        // 保存の時にDataIDを確定させる場合は継承先で
        // オーバーライドして処理を記述(ZmstController参照)
        // =======================================================
        protected virtual TKey EnsureIDForSave(IBaseDataObj<TKey> obj, IDbTransaction tran) {
            return _dataObjMgr._GenerateDataID();
        }


        [HttpPost("ReName/{dataId}/{newName}")]
        public virtual async Task<IActionResult> ReName(TKey dataId, string newName) {
            var q = new RecordQuery();
            q.TargetIds = new List<object> { dataId };
            await CreateObjMgrAsync(q);

            // ① DataObj を取得
            var dataObj = (BaseDataObj<TKey>)_dataObjMgr.Get(dataId);

            if (dataObj == null)
                return BadRequest(new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = "Data not found"
                });

            // ② ローカルバリデーション（UI側と同型）
            var v = dataObj._Validate(OperationType.Rename, newName);
            if (!v.Success)
                return BadRequest(v);

            // ③ ロック要求（冪等性保証）    
            var lockst = await dataObj._SetLockAsync();

            // ④ ロック確認
            if (lockst.HasError)
                return BadRequest(new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = lockst.ErrorMessage
                });

            if (!lockst.IsTimeValid)
                return BadRequest(new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = "Lock expired"
                });

            if (!lockst.IsMine)
                return BadRequest(new NxOperationResult<TKey> {
                    ValidationErrorCode = NxValidationErrorCode.LockedByOther,
                    Message = "Locked by another user"
                });

            // ⑤ 名前変更（内部で DB 更新まで完結）
            var renameResult = await dataObj.ReNameAsync(newName);

            // ⑥ ロック解除（成功/失敗に関わらず必ず）
            await dataObj._SetUnLockAsync();

            // ⑦ 結果返却
            if (!renameResult.Success)
                return BadRequest(renameResult);


            await dataObj._UpdatePropertiesFromTblAsync(); // DB から最新状態を反映(これやっとかないとクライアントに反映されない

            return Ok(new NxOperationResult<TKey> {
                RawData = dataObj._rawData,
                UpdateAt = dataObj.UpdatedAt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ")
            });
        }
    }
}