// Copyright (c) 2026 Akino n-hatanaka
// Licensed under the Nexus Transformation License 1.0.
// See LICENSE file in the project root for full license information.

using Dapper;
using NxRebuild.Client.Pages.Auth;
using NxRebuild.shared;
using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace NxRebuild.Client.Pages.NxPrograms.DB {
    // 分割同期処理の結果
    public class NxChunkSyncResult<TKey> {
        public bool Success { get; set; }
        public bool Completed { get; set; }
        public bool InterruptedByOnDemand { get; set; }
        public int NextPageIndex { get; set; }
        public int SyncedCount { get; set; }
        public int? TotalCount { get; set; }
        public DateTime? RefreshedAt { get; set; }
        public string Message { get; set; } = string.Empty;
    }
    public interface ISyncBaseDataObjMgr<TBase, TSync, TKey> : IBaseDataObjMgr<TBase, TKey>
        where TBase : BaseDataObj<TKey>
        where TSync : SyncBaseDataObj<TKey> {
        event Action? DataChanged;
        Task<NxChunkSyncResult<TKey>> SyncAllChunksAsync(int chunkSize = 100, int startPageIndex = 0, CancellationToken cancellationToken = default);
        Task<NxChunkSyncResult<TKey>> SyncPageAsync(
                                                            int chunkSize = 100,
                                                            int pageIndex = 0,
                                                            CancellationToken cancellationToken = default);
        Task<NxOperationResult<TKey>> SyncData();
        Task<NxOperationResult<TKey>> SyncData(RecordQuery? query);
        Task<NxOperationResult<TKey>> SyncOnDemandAsync(IEnumerable<TKey> targetIds);
        Task<NxOperationResult<TKey>> LoadCatalog(RecordQuery? query = null);
        Task<NxOperationResult<TKey>> DeleteLocalCacheAsync();
    }

    public interface INotifyDataChanged {
        event Action? DataChanged;
    }

    // インスタンス生成後、Mgr が保持している PK（IdCol 以外の親 PK/FK）がある場合は、
    // 生成元）が PrimaryPKDict を使って DataObj に注入する。
    public abstract class SyncBaseDataObjMgr<TBase, TSync, TKey> : ISyncBaseDataObjMgr<TBase, TSync, TKey>, INotifyDataChanged
        where TBase : BaseDataObj<TKey>, new()
        where TSync : SyncBaseDataObj<TKey>, new() {

        protected BaseDataObjMgr<TBase, TKey> _baseDataObjMgr;
        protected HttpClient _http;
        protected CustomAuthStateProvider _auth;

        public abstract string ApiRoute { get; }


        //DataChanged のハンドラは、SyncData の枠を持った状態で呼ばれます。
        //ハンドラの中から、PauseAsync() を呼ぶメソッド(保存や削除など)を 
        //await すると、デッドロックします。再描画のような軽い処理だけにしてください。
        public event Action? DataChanged; //更新イベント

        public string primaryTblName => _baseDataObjMgr.primaryTblName;
        public string TenantCodeCol => _baseDataObjMgr.TenantCodeCol;
        public string[] DetailTableList => _baseDataObjMgr.DetailTableList;
        public string InfoTbl => _baseDataObjMgr.InfoTbl;
        public string W_primaryTblName => _baseDataObjMgr.W_primaryTblName;
        public string[] W_DetailTblList => _baseDataObjMgr.W_DetailTblList;

        public Dictionary<string, object?> ForeignKeys {
            get => _baseDataObjMgr.ForeignKeys;
            set => _baseDataObjMgr.ForeignKeys = value;
        }

        public NxDataType DataType { get => _baseDataObjMgr.DataType; set => _baseDataObjMgr.DataType = value; }

        public Guid TenantCode { get => _baseDataObjMgr.TenantCode; set => _baseDataObjMgr.TenantCode = value; }
        public Guid CurrentUserID { get => _baseDataObjMgr.CurrentUserID; set => _baseDataObjMgr.CurrentUserID = value; }

        public IDbConnection DBcon { get => _baseDataObjMgr.DBcon; set => _baseDataObjMgr.DBcon = value; }

        public IEnumerable<IBaseDataObj<TKey>> DataList {
            get => _baseDataObjMgr._dataList.Cast<IBaseDataObj<TKey>>();
        }
        public Dictionary<string, object?> PrimaryPKDict {
            get => _baseDataObjMgr.PrimaryPKDict;
            set => _baseDataObjMgr.PrimaryPKDict = value;
        }

        protected volatile bool _onDemandRequested;
        protected DateTime? _syncRefreshedAtUtc;

        // UTC 基準の同期開始時刻を返す（未同期時は BaseDataObjMgr の値をフォールバック）
        public new DateTime Refreshed_at => _syncRefreshedAtUtc ?? _baseDataObjMgr.Refreshed_at;

        public SyncBaseDataObjMgr(IDbConnection db, HttpClient? http, CustomAuthStateProvider auth,
                                  Guid tenantCode, Guid currentUserId) {
            // 呼び出し側が HttpClient を渡さなかった（null の）場合は、
            // ライブラリ側で自動的にエラーハンドラ付きの HttpClient を生成する！
            _http = http ?? NxHttpClientFactory.Create();
            _auth = auth;

            // 派生先で BaseDataObjMgr を生成すること
        }

        public virtual IBaseDataObj<TKey>? Get(TKey id) => _baseDataObjMgr.Get(id);

        // =======================================================
        // ★ TSync ラッパーインスタンスを共通設定＋分岐コールバック付きで生成するヘルパー
        //    CreateNewFolderAsync / CreateNewDataObj / InitializeAsync のすべてからここを通すことで、
        //    どの経路で作られたオブジェクトでも分岐保存時に元IDアイテムを復元できるようにする。
        // =======================================================
        protected virtual TSync CreateSyncWrapper(TBase baseObj) {
            var syncObj = new TSync();
            syncObj.Http = _http;
            syncObj.Auth = _auth;
            syncObj._dataObj = baseObj;
            syncObj.SelfObjMgr = this;
            syncObj.DBcon = DBcon;
            syncObj.TenantCode = TenantCode;
            syncObj.CurrUsrID = CurrentUserID;

            // 分岐保存発生時に元ID（oldId）側のアイテムを作り直すコールバックを配線
            syncObj.OnDataBranchedAsync = RestoreBranchedSourceAsync;
            return syncObj;
        }

        // =======================================================
        // ★ 分岐保存発生時に、元ID（oldId）側のアイテムを
        //    ローカルDBおよびマネージャーのリストへ再構築・復元するコールバック本体
        // =======================================================
        protected virtual async Task RestoreBranchedSourceAsync(TKey oldId) {
            if (EqualityComparer<TKey>.Default.Equals(oldId, default))
                return;

            // 既に元IDのオブジェクトがリストに存在する場合はそのまま更新対象になるため確認のみ
            var existingOld = _baseDataObjMgr.Get(oldId);
            if (existingOld != null) {
                Console.WriteLine($"RestoreBranchedSourceAsync: oldId={oldId} は既にリストに存在します。最新正本で同期します。");
            } else {
                Console.WriteLine($"RestoreBranchedSourceAsync: oldId={oldId} のアイテムをサーバー正本から再構築します。");
            }

            // サーバーから元ID（oldId）の最新正本JSONをオンデマンド取得し、
            // SyncDataCore 内で TSync 生成（または既存更新）・DB反映・リスト追加・SetParentAll・DataChanged 通知まで一貫実行する。
            // （もし元IDがサーバー側で他ユーザーにより削除済みだった場合も、SyncDataCore 側の削除検知で適切に処理される）
            await SyncOnDemandAsync(new[] { oldId });
        }


        // =======================================================
        // 非同期でフォルダを生成・保存し、成功したらリストに追加する（Base側と同一の安全な流れ）
        // =======================================================
        public virtual async Task<IBaseDataObj<TKey>> CreateNewFolderAsync(TKey? parentID, string folderName = "NewFolder") {
            // 1. ベースオブジェクト生成 ＆ 初期設定
            var baseObj = _baseDataObjMgr.CreateNewDataObj(parentID);
            baseObj.DataType = NxDataType.Folder;

            if (!string.IsNullOrEmpty(baseObj.NameColName)) {
                ((BaseDataObj<TKey>)baseObj)._SetProperties(new Dictionary<string, object?> {
                    [baseObj.NameColName] = folderName
                });
            }

            // 2. 同期用ラッパー（TSync）で包む（分岐コールバックもここで自動設定）
            var syncObj = CreateSyncWrapper((TBase)baseObj);

            // 3. ワーキングメモリを作って保存を実行
            var workingRaw = new Dictionary<string, object?>();
            syncObj.CreateWorkingMemory(workingRaw);

            if (!string.IsNullOrEmpty(syncObj.NameColName)) {
                workingRaw[syncObj.NameColName] = folderName;


                var result = await syncObj.SaveAsync(workingRaw);
                if (!result.Success) {
                    // 保存に失敗した場合は例外を投げるだけでよく、
                    // リストに未登録なのでゴミ掃除（Remove）の必要すらない！
                    throw new Exception($"フォルダの作成に失敗しました: {result.Message}");
                }
            }

            // 4. 保存が完全に成功したので、ここで初めてリストに追加し親子関係を確定させる
            _baseDataObjMgr.InsertNewDataItem(syncObj);

            return syncObj;
        }

        //新しいデータオブジェクトを作成する。
        //PKが複数ある場合は、オーバーライドしてPKDictで設定する。
        public virtual IBaseDataObj<TKey> CreateNewDataObj(TKey? parentID) {
            var baseObj = _baseDataObjMgr.CreateNewDataObj(parentID);
            var syncObj = CreateSyncWrapper((TBase)baseObj);
            //_baseDataObjMgr._dataList.Add(syncObj);//親の登録（Setparent）はまだしない
            return syncObj;
        }


        public virtual void SetParent(IBaseDataObj<TKey> obj) {
            _baseDataObjMgr.SetParent(obj);
        }

        public virtual void SetParentAll() {
            _baseDataObjMgr.SetParentAll();
        }


        public virtual void InsertNewDataItem(IBaseDataObj<TKey> obj) {
            _baseDataObjMgr.InsertNewDataItem(obj);
        }


        // データベースからデータを取得する（クライアント・サーバー共用）
        public virtual async Task InitializeAsync(RecordQuery q) {
            //SyncDataの一時停止
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            // BaseDataObjでプロパティをロード
            await _baseDataObjMgr.InitializeAsync(q);

            // ★ Sync 用の新しいリストを作る
            var syncList = new List<IBaseDataObj<TKey>>();

            foreach (var baseObj in _baseDataObjMgr._dataList) {//ここではDataListで呼び出してはいけない
                var syncObj = CreateSyncWrapper((TBase)baseObj);
                syncList.Add(syncObj);
            }

            // ★ Base の DataList を Sync のリストで丸ごと挿げ替え
            if (syncList != null) {
                _baseDataObjMgr._dataList = syncList;

                SetParentAll();
            }
        }

        public virtual async Task<IEnumerable<dynamic>> LoadRecordsAsync() {
            string sql = $"SELECT * FROM \"{primaryTblName}\" WHERE \"{TenantCodeCol}\" = @TenantCode;";
            return await DBcon.QueryAsync<dynamic>(sql, new { TenantCode = TenantCode });
        }

        // =======================================================
        // サーバー側との同期処理を行う
        // Nxではローカル正史を保持し、サーバーは正史の写像を返すだけの世界線のため、
        // 差分検出や競合解決は必要ありません。
        // 通信は「正史スナップショット(JSON)の受信」が唯一の役割となります。
        //
        // 通信失敗時はスナップショット更新が進まないだけでローカル正史は壊れません。
        // そのためネットワーク例外・タイムアウト・APIエラーが発生しても、
        // ローカル側の整合性が崩れることはありません。次回の同期で解決されます。
        // 
        // 同期を担うメソッドは
        // 1. SyncData() : 従来の引数なしの同期（既存呼び出しを維持するため）
        // 2. SyncData(RecordQuery) : RecordQuery を受け取れるようにした新しい同期（オーバーロード版）
        // 3. SyncDataCore(RecordQuery) : 同期要求処理の核でクエリをシリアライズ、あるいは URL/クエリパラメータとしてサーバーに投げる
        // 4. SyncOnDemandAsync : オンデマンド同期
        // 5. SyncPageAsync : ページ単位の同期（バックグラウンドで一部づつ同期をする場合に使用）
        // 6. SyncAllChunksAsync：全データのチャンク単位の同期（バックグラウンド同期向け
        // 7. LoadCatalog : 同期完了までにクライアントにデータの存在を知らせるためのプリロードデータとしてのカタログ情報を返す 
        // =======================================================

        public virtual async Task<NxOperationResult<TKey>> LoadCatalog(
                                                                RecordQuery? query = null) {
            var url = $"{ApiRoute}/catalog";

            if (query != null) {
                var queryParams = new List<string>();

                if (query.PageIndex > 0)
                    queryParams.Add($"pageIndex={query.PageIndex}");

                if (query.PageSize > 0)
                    queryParams.Add($"pageSize={query.PageSize}");

                if (query.TargetIds is { Count: > 0 }) {
                    queryParams.Add(
                        "ids=" +
                        string.Join(",", query.TargetIds));
                }

                if (queryParams.Count > 0) {
                    url += "?" + string.Join("&", queryParams);
                }
            }

            var response = await _http.GetAsync(url);

            if (!response.IsSuccessStatusCode) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode =
                        NxOperationErrorCode.HttpError,
                    Message = $"HTTPエラー: {response.StatusCode}"
                };
            }

            List<Dictionary<string, object?>>? rows;

            try {
                rows =
                    await response.Content
                        .ReadFromJsonAsync<
                            List<Dictionary<string, object?>>>();
            } catch (Exception ex) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode =
                        NxOperationErrorCode.ResponseParseError,
                    Message = $"レスポンス解析エラー: {ex.Message}"
                };
            }

            if (rows == null) {
                return new NxOperationResult<TKey> {
                    Message = "カタログが取得できませんでした"
                };
            }


            foreach (var row in rows) {
                var obj = CreateNewDataObj(default);

                obj._SetProperties(row);
                //DataType が DataType と同じ(Folderではない)場合は、NxDataType.Catalog に上書きする
                if (obj.DataType == DataType)
                    obj.DataType = NxDataType.Catalog;
                _baseDataObjMgr._dataList.Add(obj);

            }

            SetParentAll();

            DataChanged?.Invoke();

            return new NxOperationResult<TKey> {
                Message = "Catalog loaded"
            };
        }

        /// <summary>
        /// オンデマンド同期から割り込みを要求する。
        /// 進行中のチャンクが完了したタイミングで処理を譲る。
        /// </summary>
        public void RequestOnDemandInterrupt() {
            _onDemandRequested = true;
        }

        /// <summary>
        /// オンデマンド同期要求フラグをクリアする。
        /// </summary>
        public void ClearOnDemandInterrupt() {
            _onDemandRequested = false;
        }

        /// <summary>
        /// 指定されたIDリストを対象にオンデマンド同期を実行する。
        /// </summary>
        public virtual async Task<NxOperationResult<TKey>> SyncOnDemandAsync(IEnumerable<TKey> targetIds) {
            var ids = targetIds?
                .Where(id => id != null)
                .Distinct()
                .Cast<object>()
                .ToList() ?? new List<object>();

            //成功扱い
            if (ids.Count == 0) {
                return new NxOperationResult<TKey> {
                    Message = "同期対象のIDがありません"
                };
            }

            RequestOnDemandInterrupt();
            try {
                using var slot = await NxSyncControl.For(DBcon).AcquireSyncSlotAsync();
                if (slot == null) return new NxOperationResult<TKey> { Message = "キャンセルされました" };
                return await SyncDataCore(new RecordQuery { TargetIds = ids });
            } finally {
                ClearOnDemandInterrupt();
            }
        }

        /// <summary>
        /// 指定ページ単位のチャンクで同期を実行する（バックグラウンド同期、ページ遷移型アプリ向け）。
        /// 同期済の件数は返せないため呼び出しもとで管理する事
        /// </summary>
        public virtual async Task<NxChunkSyncResult<TKey>> SyncPageAsync(
                                                            int chunkSize = 100,
                                                            int pageIndex = 0,
                                                            CancellationToken cancellationToken = default) {

            if (chunkSize <= 0) chunkSize = 100;
            int currentPage = Math.Max(pageIndex, 0);

            NxChunkSyncResult<TKey> Result(
                bool success, string message,
                bool completed = false,
                bool interrupted = false,
                int nextPage = -1,
                int syncedCount = 0,
                int totalCount = 0) => new() {
                    Success = success,
                    Completed = completed,
                    InterruptedByOnDemand = interrupted,
                    NextPageIndex = nextPage < 0 ? currentPage : nextPage,
                    SyncedCount = syncedCount,
                    TotalCount = totalCount,
                    RefreshedAt = _syncRefreshedAtUtc,
                    Message = message
                };

            if (cancellationToken.IsCancellationRequested)
                return Result(false, "キャンセルされました");

            if (_onDemandRequested)
                return Result(true, "オンデマンド同期要求のためチャンク同期を一時中断しました", interrupted: true);


            // 一時停止の解除待ちと枠の確保は AcquireSyncSlotAsync がまとめて行う
            // (TryBeginSync を使う SyncData だと、枠が埋まっているときにスキップされてしまう)
            NxOperationResult<TKey> chunkResult;
            try {
                using var slot = await NxSyncControl.For(DBcon).AcquireSyncSlotAsync(cancellationToken);
                if (slot == null)
                    return Result(false, "キャンセルされました");

                chunkResult = await SyncDataCore(new RecordQuery {
                    PageIndex = currentPage,
                    PageSize = chunkSize
                });
            } catch (OperationCanceledException) {
                return Result(false, "キャンセルされました");
            }

            if (!chunkResult.Success)
                return Result(false, chunkResult.Message);

            // PageIndex は0始まり、TotalPageCnt は総ページ数
            bool completed = currentPage + 1 >= chunkResult.TotalPageCnt;

            return Result(true,
                completed ? "Page sync completed" : "Page sync step completed",
                completed: completed,
                nextPage: completed ? currentPage : currentPage + 1,
                syncedCount: chunkResult.SyncItems?.Count ?? 0,
                totalCount: chunkResult.TotalCount);
        }


        /// <summary>
        /// 全ページをページ単位のチャンクで同期を実行する（バックグラウンド同期向け）。
        /// </summary>
        public virtual async Task<NxChunkSyncResult<TKey>> SyncAllChunksAsync(
            int chunkSize = 100, int startPageIndex = 0, CancellationToken cancellationToken = default) {

            if (chunkSize <= 0) chunkSize = 100;
            int currentPage = Math.Max(startPageIndex, 0);
            int totalSynced = 0;
            int? totalCount = null;

            NxChunkSyncResult<TKey> Result(bool success, bool completed, bool interrupted, string message) => new() {
                Success = success,
                Completed = completed,
                InterruptedByOnDemand = interrupted,
                NextPageIndex = currentPage,
                SyncedCount = totalSynced,
                TotalCount = totalCount,
                RefreshedAt = _syncRefreshedAtUtc,
                Message = message
            };

            while (!cancellationToken.IsCancellationRequested) {
                var step = await SyncPageAsync(chunkSize, currentPage, cancellationToken);

                totalSynced += step.SyncedCount;
                if (step.TotalCount.HasValue) totalCount = step.TotalCount;

                if (!step.Success)
                    return Result(false, false, false, step.Message);

                if (step.InterruptedByOnDemand)                 // 同じページから再開できるよう currentPage はそのまま
                    return Result(true, false, true, step.Message);

                currentPage = step.NextPageIndex;

                if (step.Completed)
                    return Result(true, true, false, "Chunk sync completed");

                await Task.Yield();
            }
            return Result(false, false, false, "キャンセルされました");
        }


        // 1. 従来の引数なしの SyncData（既存の呼び出しをそのまま維持するため）
        public virtual async Task<NxOperationResult<TKey>> SyncData() {
            return await SyncData(null);
        }

        // 2. RecordQuery を受け取れるようにした新しい SyncData（オーバーロード版）
        public virtual async Task<NxOperationResult<TKey>> SyncData(RecordQuery? query) {
            using var slot = NxSyncControl.For(DBcon).TryBeginSync();
            if (slot == null)
                return new NxOperationResult<TKey> { Message = "操作中のため同期をスキップしました" };

            return await SyncDataCore(query);
        }

        // 3. Core 側の処理でクエリをシリアライズ、あるいは URL/クエリパラメータとしてサーバーに投げる
        protected virtual async Task<NxOperationResult<TKey>> SyncDataCore(RecordQuery? query = null) {
            DateTime refreshed_at = Refreshed_at;

            //同期条件がある場合は全ての条件を満たすデータを取得するため、Refreshed_at は最小値を設定することで無視する
            if (query != null)
                refreshed_at = DateTime.MinValue;


            var url = $"{ApiRoute}/sync/{refreshed_at:O}";
            var isQueried = false;
            // もし query があれば、ページング情報などをクエリパラメータとして付与する
            if (query != null) {
                var queryParams = new List<string>();
                if (query.PageIndex > 0) queryParams.Add($"pageIndex={query.PageIndex}");
                if (query.PageSize > 0) queryParams.Add($"pageSize={query.PageSize}");
                if (query.TargetIds is { Count: > 0 })
                    queryParams.Add("ids=" + string.Join(",", query.TargetIds));

                isQueried = true;   // query があれば常に「絞り込み同期」扱い
                if (queryParams.Count > 0) url += "?" + string.Join("&", queryParams);
            }

            HttpResponseMessage response = await _http.GetAsync(url);

            if (!response.IsSuccessStatusCode) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.HttpError,
                    Message = $"HTTPエラー: {response.StatusCode}"
                };
            }

            NxOperationResult<TKey>? syncResult;

            try {
                syncResult = await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>();
            } catch (Exception ex) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ResponseParseError,
                    Message = $"レスポンス解析エラー: {ex.Message}"
                };
            }

            if (syncResult == null) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.Unknown,
                    Message = "同期結果が取得できませんでした"
                };
            }

            // サーバーが正常系の形でエラーを返してきた場合はそのまま返す
            if (!syncResult.Success)
                return syncResult;

            // ★ 検証が終わってからトランザクションを開始する（早期 return での開きっぱなしを防ぐ）
            using var tran = DBcon.BeginTransaction();

            try {
                var index = _baseDataObjMgr.BuildGetIndex();      // ループの前に1回だけ
                var n = 0;
                foreach (var item in syncResult.SyncItems) {
                    index.TryGetValue(item.DataId, out var target);

                    if (target != null) {
                        await target.JsonToTblAsync(item.Data, tran);
                    } else {
                        if (item.Data == null) continue;
                        target = CreateNewDataObj(default(TKey));
                        target.DataID = item.DataId;
                        await target.JsonToTblAsync(item.Data, tran);

                        if (target.DataType != DataType)
                            target.DataType = DataType;

                        //ここは InsertNewDataItem にしないでください
                        //InsertNewDataItem は内部で SetParent を呼びます。
                        //SetParent は親がリストに無いと ParentID を最小値に上書きします。
                        //同期では子が親より先に届くことがあるので、
                        //受信途中に呼ぶと親子情報が壊れます。リストへ追加するだけにして、
                        //親子の設定は後ろにある foreach (var obj in DataList) SetParent(obj); に
                        _baseDataObjMgr._dataList.Add(target);

                        index[item.DataId] = target;               // 後続の照会にも効くよう索引へ
                    }


                    // =======================================================
                    // 削除済みデータの扱い
                    // Nxでは削除は「正史のスナップショットに存在しない」ことで表現されます。
                    // UpdatedAt = MaxValue かつ LockedAt = MinValue の組み合わせは
                    // 「サーバーで削除済み」を意味します。
                    // =======================================================
                    if (target.UpdatedAt == DateTime.MaxValue
                        && target.LockedAt == DateTime.MinValue) {

                        await _baseDataObjMgr._DeleteDataObjFromListAsync(target.DataID, false, tran);
                    }
                    // UIへ処理を譲る（ WASM では Task.Yield だと描画されないことがある）
                    await Task.Delay(1);
                }
                tran.Commit();
            } catch (Exception ex) {
                tran.Rollback();
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.ServerException,
                    Message = $"同期処理中に例外が発生しました: {ex.Message}"
                };
            }

            // =======================================================
            // 親子関係の再構築
            // =======================================================

            SetParentAll();


            try {
                _syncRefreshedAtUtc = syncResult.RefreshedAt;
                DataChanged?.Invoke();
            } catch (Exception ex) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.Unknown,
                    Message = $"DataChanged handler ERROR: {ex.Message}"
                };
            }
            // ★ 正常終了
            return new NxOperationResult<TKey> {
                Message = "Sync completed",
                RefreshedAt = syncResult.RefreshedAt,
                SyncItems = syncResult.SyncItems,
                TotalCount = syncResult.TotalCount,
                TotalPageCnt = syncResult.TotalPageCnt
            };
        }

        public virtual async Task<NxOperationResult<TKey>> ChangeParentAsync(
                IEnumerable<TKey> dataIDs, TKey newParentId, IDbTransaction tran = null) {
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            var cmd = new ChangeParentCommand<TKey> { DataIds = dataIDs.ToList(), NewParentId = newParentId };
            var op = await _http.PostForResultAsync<TKey, ChangeParentCommand<TKey>>($"{ApiRoute}/ChangeParent", cmd);
            if (!op.Success) return op;                      // 全件失敗・通信エラー（Delete と同じ扱い）

            var failed = new List<TKey>(op.FailedIds ?? new());

            foreach (var item in op.SyncItems) {
                try {
                    var raw = JsonSerializer.Deserialize<Dictionary<string, object>>(item.Data);
                    var obj = Get(item.DataId) as ISyncBaseDataObj<TKey>;
                    if (raw == null || obj == null || !await obj.ApplyServerRowAsync(raw)) {
                        failed.Add(item.DataId);
                        continue;
                    }
                    SetParent(obj);                          // ParentDataObj を新しい親へ付け替え
                } catch (Exception ex) {
                    Console.WriteLine($"ChangeParent local apply ERROR: ID={item.DataId} {ex.Message}");
                    failed.Add(item.DataId);
                }
            }

            return new NxOperationResult<TKey> {
                FailedIds = failed,
                Message = failed.Count == 0 ? "ChangeParent completed" : "Some items failed"
            };
        }

        public virtual async Task<NxOperationResult<TKey>> DeleteDataAsync(IEnumerable<TKey> dataIDs, bool softDelete = false, IDbTransaction tran = null) {
            //SyncDataの一時停止
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            var url = $"{ApiRoute}/Delete";

            HttpResponseMessage response;

            //NetworkErrorHandler導入
            var op = await _http.PostForResultAsync<TKey, IEnumerable<TKey>>($"{ApiRoute}/Delete", dataIDs);
            if (!op.Success) return op;                      // 全件失敗・通信エラー（Delete と同じ扱い）



            // ★ API 側で失敗している場合はローカル削除は行わない

            // ★ 成功したIDだけローカルオブジェクト削除
            var failedLst = op.FailedIds ?? new List<TKey>();

            var successIds = dataIDs
                .Where(id => !failedLst.Contains(id))
                .ToList();

            foreach (var id in successIds) {
                try {
                    await _DeleteDataObjFromListAsync(id, softDelete);
                } catch (Exception ex) {
                    Console.WriteLine($"DeleteDataObjFromList ERROR: ID={id}");
                    Console.WriteLine(ex.Message);

                    // ローカル削除失敗も「失敗ID」に追加して返す
                    failedLst.Add(id);
                }
            }

            // ★ NxOperationResult を返す（APIの結果＋ローカル削除結果）
            return new NxOperationResult<TKey> {
                FailedIds = failedLst,
                Message = failedLst.Count == 0
                    ? "Delete completed"
                    : "Some items failed"
            };
        }



        protected virtual async Task<bool> _DeleteDataObjFromListAsync(TKey dataID, bool softDelete = false, IDbTransaction tran = null) {
            return await _baseDataObjMgr._DeleteDataObjFromListAsync(dataID, softDelete, tran);
        }

        /// <summary>
        /// サーバー通信を行わず、手持ちのローカルキャッシュを全件削除する。
        /// （各アイテムの _DeleteQueryExecAsync を使って Detail → Primary の順に物理削除）
        /// </summary>
        public virtual async Task<NxOperationResult<TKey>> DeleteLocalCacheAsync() {
            using var _pause = await NxSyncControl.For(DBcon).PauseAsync();

            if (DBcon.State != ConnectionState.Open) {
                DBcon.Open();
            }

            using var tran = DBcon.BeginTransaction();

            try {
                var targets = _baseDataObjMgr._dataList.ToList();

                foreach (var item in targets) {
                    if (item is not ISharedDataObj<TKey> sharedObj) {
                        throw new InvalidOperationException(
                            $"DeleteLocalCacheAsync ERROR: '{item?.GetType().Name}' does not implement ISharedDataObj<{typeof(TKey).Name}>.");
                    }

                    var deleted = await sharedObj._DeleteQueryExecAsync(tran, softDelete: false);
                    if (!deleted) {
                        throw new Exception($"DeleteLocalCacheAsync ERROR: _DeleteQueryExecAsync returned false (ID={item.DataID}).");
                    }
                }

                tran.Commit();

                _baseDataObjMgr._dataList.Clear();
                _syncRefreshedAtUtc = null;

                DataChanged?.Invoke();

                return new NxOperationResult<TKey> {
                    Message = "All local cache cleared"
                };
            } catch (Exception ex) {
                tran.Rollback();
                Console.WriteLine($"DeleteLocalCacheAsync ERROR: {ex.Message}");
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.Unknown,
                    Message = $"ローカルキャッシュ削除エラー: {ex.Message}"
                };
            }
        }

        public virtual string LoadMultipleDataAsJson(List<TKey> idList)
            => _baseDataObjMgr.LoadMultipleDataAsJson(idList);

        public virtual Task DistributeJsonDataAsync(string json)
            => _baseDataObjMgr.DistributeJsonDataAsync(json);

        public virtual void _RemoveFromList(BaseDataObj<TKey> obj)
            => _baseDataObjMgr._RemoveFromList(obj);

        // ★ 新規レコード用の空辞書（NxTypeMapper の型正本に基づく）
        protected Dictionary<string, object?> GetEmptySchema() {
            if (NxTypeMapper.Current == null)
                throw new Exception("NxTypeMap が初期化されていません。");

            return NxTypeMapper.Current.CreateEmptyRow(primaryTblName);
        }

        public virtual async Task<NxOperationResult<TKey>> ReceiveDataAsync(
                                    IBaseDataObj<TKey> sourceObj,
                                    TKey? parentID = default) {
            try {
                // =====================================
                // 型チェック
                // =====================================

                if (sourceObj.DataType != this.DataType) {
                    return new NxOperationResult<TKey> {
                        OperationErrorCode = NxOperationErrorCode.DataTypeMismatch,
                        FailedIds = new List<TKey> { sourceObj.DataID },
                        Message = "Data type mismatch"
                    };
                }

                // =====================================
                // 新規作成
                // =====================================

                var newObj = CreateNewDataObj(parentID);

                // =====================================
                // 送信データ取得
                // =====================================

                var sendData = await sourceObj.SendDataAsync();

                // =====================================
                // 受信処理
                // =====================================

                var receiveResult = await newObj.ReceiveExecAsync(sendData);
                if (!receiveResult.Success) {
                    return receiveResult;
                }



                // =====================================
                // Managerへ登録、親子関係設定
                // =====================================

                InsertNewDataItem(newObj);


                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.None,
                    FailedIds = new List<TKey>()
                };
            } catch (Exception ex) {
                return new NxOperationResult<TKey> {
                    OperationErrorCode = NxOperationErrorCode.Unknown,
                    FailedIds = new List<TKey> { sourceObj.DataID },
                    Message = $"An unknown error occurred: {ex.Message}"
                };
            }
        }
    }
}