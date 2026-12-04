# Nxアーキテクチャ マニュアル（ローカルCRUD編）

## 1. 扱えるエンティティの種類

Nxアーキテクチャ（`NxRebuild.shared`）では、データのまとまり方に応じて以下の3種類のエンティティを扱うことができます[cite: 4]。

* **単一レコード（1テーブル・1レコード）**
  * プライマリテーブルの1レコードだけで完結するシンプルなエンティティ（ディテールテーブルなし）
* **複数レコード（1エンティティ＝複数レコードの集合）**
  * レシート（伝票ヘッダ＋複数の商品明細）や料理データ（料理名＋複数の材料データ）のように、複数の基本データの集まりを「1つのエンティティ」として扱う構成
* **複数テーブル・複数レコード**
  * 1つのエンティティが複数のテーブル・複数のレコードにまたがる構成（例：料理ヘッダ＋材料明細＋工程明細など）[cite: 4]

---

## 2. エンティティの構成とスキーマ設計

複数レコード、または複数テーブル・複数レコードにまたがるエンティティを扱う場合、それらを**1つのエンティティとしてまとめるメタ情報として「プライマリテーブルに1レコード」**と、**明細データである「ディテールテーブルに1つ以上のレコード」**を持つ構成としてデータベーススキーマを設計します[cite: 4]。

### プライマリテーブル（正本・メタ情報）

エンティティ全体を1つにまとめる親テーブルです[cite: 4, 5]。メタデータ属性（`[NxObjsMetaData]`）で各システムカラムを指定し、その他のアプリケーション固有カラムは特別な設定なしでそのまま読み込まれます[cite: 4]。

* **主な管理項目**
  * エンティティを表す情報（ID：`IdCol` / `IdColName`、エンティティ名：`NameCol` / `NameColName`、データの種類：`DataTypeCol` / `DataType`）
  * 階層管理用項目（親データID：`ParentIDCol` / `ParentIDColName`）
    * UIでフォルダツリー形式のエンティティ管理・一覧表示を行う場合に使用します。UIがツリー表示をサポートしない（不要な）場合は設定しなくて問題ありません
  * テナント境界（テナントコード：`TenantCodeCol`）
  * 更新・排他ロック管理（更新日時：`UpdateAtCol` / `UpdatedAtCol`、ロック日時：`LockedAtCol`、ロックユーザー：`LockedByCol`）
  * アプリケーション固有データ（特別の設定なしで読み込み可能）[cite: 4, 5]

### ディテールテーブル（明細行）

エンティティの明細行を保持するテーブルです[cite: 4, 5]。1つのエンティティに対して複数のレコードを持つことができ、プライマリテーブルがこのレコード群を1つのエンティティとしてまとめる役割を果たします[cite: 4]。また、ディテールテーブル自体は複数持つことが可能です[cite: 4, 5]。

* **必要なカラム**
  * プライマリテーブルで設定するデータID（親と紐づくID：`IdCol` / `IdColName`）
  * テナントID（`TenantCodeCol`）
  * 明細行を一意に識別するキー（`DetailTblPKJson` で定義）
  * その他アプリケーション固有データ[cite: 4, 5]

---

## 3. メタデータ属性（`[NxObjsMetaData]`）の設定項目

`BaseDataObj<TKey>` を継承する具象クラスに `[NxObjsMetaData]` を付与して構成を定義します（コンストラクタで読み込まれ、`primaryTblName`・`DetailTableList`・`W_primaryTblName`・`W_DetailTblList` 等に反映されます）[cite: 4, 5]。

| メタデータ属性プロパティ | `BaseDataObj` 側プロパティ | 必須/任意 | 役割 |
| :--- | :--- | :--- | :--- |
| `PrimaryTable` | `primaryTblName` | 必須 | プライマリテーブル名 |
| `PriTblPKColList` | `_primaryTblPKList` | 必須 | プライマリテーブルのPK列名配列（複合PK対応） |
| `IdCol` | `IdColName` | 必須 | エンティティIDのカラム名 |
| `TenantCodeCol` | `TenantCodeCol` | 必須 | テナントコードのカラム名 |
| `NameCol` | `NameColName` | 任意 | エンティティ名のカラム名 |
| `DataTypeCol` / `DataType` | `DataType` | 任意 | データの種類（列がある場合は `DataTypeCol`、固定の場合は `DataType`） |
| `ParentIDCol` | `ParentIDColName` | 任意 | 親データIDのカラム名（**フォルダツリー表示を行うUIでのみ設定**） |
| `RootName` | - | 任意 | フォルダツリー表示時のルートノード名（未設定時はルートノード非生成） |
| `DetailTableList` | `DetailTableList` | 任意 | ディテールテーブル名の配列（複数指定可） |
| `DetailTblPKJson` | `_detailTblPKList` | ディテール有時は必須 | ディテールテーブルごとのPK定義（JSON形式） |
| `UpdateAtCol` / `LockedAtCol` / `LockedByCol` | `UpdatedAtCol` / `LockedAtCol` / `LockedByCol` | 任意 | 更新日時・ロック日時・ロックユーザーのカラム名 |
| `WorkPriTable` / `WorkDtlTblList` | `W_primaryTblName` / `W_DetailTblList` | 任意 | 編集用ワークテーブル名（未使用時は正本と同じテーブル名を指定）[cite: 4, 5]

---

## 4. マネージャー（`BaseDataObjMgr`）の役割と使い方

エンティティのインスタンス（`BaseDataObj<TKey>`）をまとめて管理・生成・検索・削除するのがマネージャー（`BaseDataObjMgr<T, TKey>`、および `IBaseDataObjMgr` / `IsrvBaseDataObjMgr`）です[cite: 4, 6]。個別のデータ操作は各 `DataObj` が担い、**集合としての管理や一覧操作は `Mgr` が担当**します[cite: 4]。

### 主な役割

* **エンティティ一覧の保持と取得**：読み込んだオブジェクト群を `_dataList`（`DataList`）で保持し、`Get(id)` や `BuildGetIndex()` で検索できます
* **新規オブジェクトの生成と登録**：`CreateNewDataObj(parentID)` で初期値・テナント・ユーザー・PK/FK・IDなどをセットしたインスタンスを生成し、`InsertNewDataItem(obj)` でリスト登録と親子付けを行います（フォルダ作成用の `CreateNewFolderAsync` も用意されています）
* **条件検索と取得（`RecordQuery`）**：`InitializeAsync(query)` または `_LoadRecordsAsync(query)` を通じてDBからレコードを取得します。テナント境界（`TenantCode`）や `ForeignKeys` は自動で条件に含まれ、`PageSize > 0` のときは `_BuildCountSql` で総件数を算出して `query.TotalCount` にセットされます
* **構造上の親の指定（`ForeignKeys`）**：階層構造データを扱う際、構造上の親（例：献立データ内の料理データを扱う場合の「献立ID」など）を `ForeignKeys` に設定します。設定されたキー・値はマネージャーの検索や新規オブジェクト生成、および `DataObj` 側の `BuildWhere`（対象テーブルに該当列がある場合）に反映されます
* **UIフォルダツリー用の親子付け（`ParentID` / `RootName`）**：UIでフォルダツリー表示を行う場合は、`SetParent(obj)` / `SetParentAll()` により `ParentID` から `ParentDataObj` を紐づけます（クライアント側で `RootName` 指定時はルートノードが生成されます）
* **一括削除・JSON連携・コピー受信**：`DeleteDataAsync` による順次削除（バリデーション付き）、`LoadMultipleDataAsJson` / `DistributeJsonDataAsync` によるJSON入出力、`ReceiveDataAsync` によるデータ受け渡し処理を備えています[cite: 4, 6]

> **ヒント（UI側での絞り込みについて）**
> 極端なデータ数にならない限り、検索条件をSQLや `RecordQuery` で複雑に作り込みすぎず、DBからは必要な単位で読み込んだうえで、UI側で `Mgr.DataList` を走査して最終的な絞り込みや条件判定を行うと実装をシンプルに保てます[cite: 4, 6]。

// 例：Mgr.DataList を走査してUI側で細かい条件を絞り込む
var filtered = mgr.DataList
    .Where(x => x.DataType == NxDataType.Normal)
    .Where(x => x.DataName.Contains(searchText, StringComparison.OrdinalIgnoreCase))
    .ToList();

### `RecordQuery` の使い方例と生成されるSQLの例

検索条件・ID指定・ソート・ページングは `RecordQuery` にまとめて `InitializeAsync(query)` または `_LoadRecordsAsync(query)` に渡します[cite: 4, 6]。

#### 1. 基本的な使用例（AND / TargetIds / ソート / ページング）

var q = new RecordQuery {
    And = new List<Condition> {
        new Condition { Column = "Status", Operator = "=", Value = 1 },
        new Condition { Column = "DeletedAt", Operator = "IS NULL" }
    },
    TargetIds = new List<object> { 101, 102 },
    OrderBy = "Id",
    OrderDesc = false,
    PageIndex = 0,
    PageSize = 50
};

await mgr.InitializeAsync(q);
// PageSize > 0 の場合、_LoadRecordsAsync 内で総件数が q.TotalCount に格納される
int total = q.TotalCount;

`_BuildSql` が組み立てるSQLのイメージ（`primaryTblName = "recipes"`、`IdColName = "id"`、`TenantCodeCol = "tenant_code"`、`ForeignKeys = { ["kondate_id"] = 10 }` の場合）は以下の通りです[cite: 6]。

SELECT * FROM "recipes"
WHERE 1=1
  AND "tenant_code" = @TenantCode
  AND "kondate_id" = @kondate_id
  AND "id" IN (@id0, @id1)
  AND "Status" = @Status
  AND "DeletedAt" IS NULL
ORDER BY "Id" ASC
LIMIT 50 OFFSET 0

また、`PageSize > 0` のときは `_BuildCountSql` によりページングを除いた件数取得SQL（`SELECT COUNT(*) FROM "recipes" WHERE 1=1 ...`）が実行され、`query.TotalCount` に反映されます[cite: 6]。

#### 2. `OR` 条件を含む実装例（異なる列でのOR指定例）

`_LoadRecordsAsync` では `foreach (var c in query.Or) param[c.Column] = c.Value;` のように `Column` 名をキーにしてパラメータ辞書へ格納されます[cite: 6]。そのため、同一カラムに対して異なる値を `Or` で並べるとパラメータが上書きされる点に注意し、異なるカラム同士の `OR` 条件や、必要に応じて派生側でパラメータ名を分けて扱う形が安全です[cite: 6]。

// 異なるカラム同士を OR でつなぐ例（例：CategoryCode = "A" または SubCategoryCode = "B"）
var orQuery = new RecordQuery {
    And = new List<Condition> {
        new Condition { Column = "Status", Operator = "=", Value = 1 }
    },
    Or = new List<Condition> {
        new Condition { Column = "CategoryCode", Operator = "=", Value = "A" },
        new Condition { Column = "SubCategoryCode", Operator = "=", Value = "B" }
    },
    OrderBy = "Id",
    OrderDesc = false
};

await mgr.InitializeAsync(orQuery);

生成されるSQLのイメージは以下の通りです[cite: 6]。

SELECT * FROM "recipes"
WHERE 1=1
  AND "tenant_code" = @TenantCode
  AND "Status" = @Status
  AND ("CategoryCode" = @CategoryCode OR "SubCategoryCode" = @SubCategoryCode)
ORDER BY "Id" ASC

#### 3. 同一カラムで `OR` 検索したい場合の派生実装例

同一カラム（例：`CategoryCode`）に対して複数候補を `OR` 検索したい場合は、基底の `Or`（`param[c.Column]` 上書き）を避け、派生クラスで `_BuildSql` をオーバーライドして一意のパラメータ名（`@or_0`, `@or_1` など）を割り当てる方法があります[cite: 6]。

public class CustomRecipeMgr : BaseDataObjMgr<RecipeObj, int> {
    public CustomRecipeMgr(IDbConnection db, Guid tenantCode, Guid currUserID)
        : base(db, tenantCode, currUserID) { }

    public override int _GenerateDataID() => 0; // 採番ロジックを実装

    public override string _BuildSql(RecordQuery? q) {
        if (q == null || q.Or.Count <= 1)
            return base._BuildSql(q);

        var copy = new RecordQuery {
            And = q.And,
            Or = new List<Condition>(),
            Keyword = q.Keyword,
            PageIndex = q.PageIndex,
            PageSize = q.PageSize,
            OrderBy = q.OrderBy,
            OrderDesc = q.OrderDesc,
            TargetIds = q.TargetIds
        };

        var baseSql = base._BuildSql(copy);
        var parts = new List<string>();

        for (int i = 0; i < q.Or.Count; i++) {
            var c = q.Or[i];
            ValidateColumn(c.Column);
            var op = c.Operator?.Trim().ToUpperInvariant() ?? "=";
            if (op == "IS NULL" || op == "IS NOT NULL")
                parts.Add($@"""{c.Column}"" {op}");
            else if (c.Value == null && (op == "=" || op == "IS"))
                parts.Add($@"""{c.Column}"" IS NULL");
            else if (c.Value == null && (op == "<>" || op == "!=" || op == "IS NOT"))
                parts.Add($@"""{c.Column}"" IS NOT NULL");
            else
                parts.Add($@"""{c.Column}"" {op} @or_{i}");
        }

        var orClause = $@" AND ({string.Join(" OR ", parts)})";
        var orderIdx = baseSql.IndexOf(" ORDER BY ", StringComparison.Ordinal);
        var limitIdx = baseSql.IndexOf(" LIMIT ", StringComparison.Ordinal);
        var insertPos = orderIdx >= 0 ? orderIdx : (limitIdx >= 0 ? limitIdx : baseSql.Length);
        return baseSql.Insert(insertPos, orClause);
    }
}

#### 4. `Condition` の演算子・NULL判定・`Keyword` 拡張の記述例

var nullCondQuery = new RecordQuery {
    And = new List<Condition> {
        // Value が null の場合、Operator が "=" / "IS" なら IS NULL に変換される
        new Condition { Column = "ParentId", Operator = "=", Value = null },
        // Value が null で Operator が "<>" / "!=" / "IS NOT" なら IS NOT NULL に変換される
        new Condition { Column = "Code", Operator = "<>", Value = null },
        // LIKE 検索（パラメータ側でワイルドカードを含める）
        new Condition { Column = "Name", Operator = "LIKE", Value = "%カレー%" }
    }
};

await mgr.InitializeAsync(nullCondQuery);

生成されるSQLのイメージは以下の通りです[cite: 6]。

SELECT * FROM "recipes"
WHERE 1=1
  AND "tenant_code" = @TenantCode
  AND "ParentId" IS NULL
  AND "Code" IS NOT NULL
  AND "Name" LIKE @Name

基底の `_BuildSql` には `Keyword` をSQL条件へ変換する処理は入っていないため、キーワード検索を使いたい場合は派生マネージャー側で `_BuildSql` をオーバーライドします[cite: 4, 6]。

public class KeywordRecipeMgr : BaseDataObjMgr<RecipeObj, int> {
    public KeywordRecipeMgr(IDbConnection db, Guid tenantCode, Guid currUserID)
        : base(db, tenantCode, currUserID) { }

    public override int _GenerateDataID() => 0; // 採番ロジックを実装

    public override string _BuildSql(RecordQuery? q) {
        var sql = base._BuildSql(q);

        if (q != null && !string.IsNullOrWhiteSpace(q.Keyword)) {
            ValidateColumn("Name");
            var kwClause = @" AND ""Name"" LIKE @Keyword";
            var orderIdx = sql.IndexOf(" ORDER BY ", StringComparison.Ordinal);
            var limitIdx = sql.IndexOf(" LIMIT ", StringComparison.Ordinal);
            var insertPos = orderIdx >= 0 ? orderIdx : (limitIdx >= 0 ? limitIdx : sql.Length);
            sql = sql.Insert(insertPos, kwClause);
        }

        return sql;
    }
}

* **注意点（バリデーション・インジェクション対策と実装仕様）**
  * `Condition.Column` は null・空白・スペースを禁止しており、`Operator` は許可リスト（`=`、`<>`、`>`、`<`、`>=`、`<=`、`LIKE`、`IS`、`IS NOT`、`IS NULL`、`IS NOT NULL`）で検証されます
  * `_BuildSql` の `FormatCondition` と `OrderBy` では `ValidateColumn` が呼ばれ、`NxTypeMapper.HasColumn(_priymaryTableName, column)` に存在しない列名を指定すると `ArgumentException` になります
  * `RecordQuery.Or` で同一カラムを複数指定する際、`_LoadRecordsAsync` では `param[c.Column] = c.Value` として辞書に格納されるため、同一カラムに対して異なるOR値を渡したい場合は条件の持ち方やクエリ組み立てに注意してください[cite: 6]

### 基本的な利用の流れ

1. **インスタンス化**：`DBcon`、`TenantCode`、`CurrentUserID` を渡して派生マネージャーを生成します（コンストラクタ内で `[NxObjsMetaData]` が読み込まれます）[cite: 4, 6]。
2. **絞り込み条件の設定（必要に応じて）**：構造上の親がある場合は `ForeignKeys`（例：`["kondate_id"] = kondateId`）を設定し、固定PKがある場合は `PrimaryPKDict` を設定します[cite: 4, 6]。
3. **初期化・読み込み**：`await mgr.InitializeAsync(query);` を呼び出してデータを読み込みます（コンストラクタではDBアクセスしません）[cite: 4, 6]。
4. **操作**：`mgr.DataList` や `mgr.Get(id)` で対象エンティティを取得して編集・保存したり、`mgr.CreateNewDataObj(...)` で新規作成したり、`mgr.DeleteDataAsync(...)` で削除したりします[cite: 4, 6]。

---

## 5. ローカルCRUDの基本操作と注意点

ここまでの構成が整うことで、**ローカルデータCRUDおよびスタンドアロンシステム開発のコアとして使用可能**になります[cite: 4]。同期ラッパーが付く場合でも、UI側が使う基本操作はこのローカルCRUDのメソッド群がベースになります[cite: 4]。

### 基本操作の流れ

* **一覧・データの読み込み**
  * マネージャーを生成し、`ForeignKeys` や `RecordQuery` を必要に応じて設定したうえで `await mgr.InitializeAsync(query)` を呼び出します
  * 読み込んだデータは `mgr.DataList` や `mgr.Get(id)` から参照できます
* **新規作成と保存**
  * `mgr.CreateNewDataObj(parentID)` で新規オブジェクトを生成します
  * ワークテーブル（`W_primaryTblName` / `W_DetailTblList`）に過去の削除済みIDのデータ等が残っている可能性を考慮し、`CreateNewDataObj` でID・PK・FKがセットされた後に `await obj.DataOpenAsync()` を呼び出すと、内部でワーク側の残存データが削除・整理され、クリーンな状態から開始できます
  * `obj.CreateWorkingMemory(workingRaw)` で編集用の作業辞書（ワーキングメモリ）を作成し、値をセットしたうえで `await obj.SaveAsync(workingRaw)` で保存します
  * 新規確定後にマネージャーの管理リストへ載せる場合は `mgr.InsertNewDataItem(obj)` を呼びます
* **既存データの編集・保存**
  * 編集開始時に `await obj.DataOpenAsync()` を呼び出し（ワークテーブル利用時は `W_primaryTblName` / `W_DetailTblList` のワーク領域が準備されます）、編集後に `await obj.SaveAsync(workingRaw)` で保存し、終了時に `await obj.DataCloseAsync()` を呼び出します
* **削除**
  * マネージャーの `await mgr.DeleteDataAsync(ids, softDelete: false)` を呼び出して削除します[cite: 4, 5]

### 実装・利用時の重要な注意点

* **インターフェース経由でアクセスする**
  * オブジェクトやマネージャーを操作する際は、具象クラスに直接依存するのではなく、原則としてインターフェース（`IBaseDataObj<TKey>`、`IBaseDataObjMgr<T, TKey>`、および各エンティティ／マネージャー用インターフェース）経由でアクセスしてください
* **アンダースコア（`_`）付きメソッドには極力アクセスしない**
  * 本来 `protected` とすべき内部処理メソッドも、通信機能を拡張するラッパークラスから呼び出す都合上 `public` になっているものがあります
  * 先頭に `_` が付いたメソッド（例：`_SetProperties`、`_RemoveFromList`、`_LoadRecordsAsync`、`_BuildSql` 等）は内部・ラッパー向けのため、通常のアプリ／UIコードからは極力直接呼ばず、公開されている通常メソッドやインターフェースの機能を利用してください[cite: 4, 5, 6]

---

## 6. エンティティの作成・編集・保存・削除の流れ

ローカルデータにおけるエンティティのライフサイクルは、基本的に `DataObj` と `Mgr` を組み合わせて進めます[cite: 4]。画面やエンティティの性質によって細かい手順に違いはありますが、押さえるべき基本の流れは次の通りです[cite: 4]。

### 1. 新規作成の流れ

新規作成には、大きく分けて「編集画面を開いてから保存するパターン」と「先にワーク領域へ仮保存してから編集画面を開くパターン」があります[cite: 4]。ワークテーブルを使うエンティティ（`primaryTblName != W_primaryTblName`）では、過去の削除済みIDデータなどがワークテーブルに残っている場合でも、`CreateNewDataObj` でID・PK・FKがセットされた後に `await obj.DataOpenAsync()` を呼ぶことで、内部の `_DeleteWorksAsync()` によってワーク側の残存データが整理され、クリーンな状態から開始できます[cite: 4, 5, 6]。

* **基本パターン（`CreateNewDataObj` → `DataOpenAsync` → 編集 → `SaveAsync` → `InsertNewDataItem`）**
  * 一覧画面側では新規ID（`0` や `Guid.Empty` など）と `ParentID` を渡して編集画面を開きます
  * 編集画面側で `mgr.CreateNewDataObj(parentID)` を使って新規エンティティインスタンスを生成します
  * `await obj.DataOpenAsync()` を呼び出します（ワークテーブルがある場合は残存データが削除・初期化されます。`BuildWhere` でPK／FKを参照するため、ID・PK・FKが確定した後に呼び出してください）
  * `obj.CreateWorkingMemory(workingRaw)`（明細がある場合は `obj.CreateWorkingDetailTables(workingSubTables)` も）で編集用メモリを作り、入力値をセットします
  * `await obj.SaveAsync(workingRaw, workingSubTables)` で保存し、成功後に `mgr.InsertNewDataItem(obj)` でマネージャーの管理リスト（および親子関係）に登録します
* **事前ワーク保存パターン（料理編集の例）**
  * 新規作成時に `CreateNewDataObj` でインスタンスを作り `await obj.DataOpenAsync()` でワーク領域を整えたあと、一時的に `SaveWorkingAsync` でワークテーブルへ仮保存してから画面編集・本保存（`SaveAsync`）へつなげる実装もあります。新規確定後に `_committed` フラグ等で二重登録や `DataCloseAsync` の扱いを制御しています[cite: 4, 5]

### 2. 既存データの編集・保存の流れ

* **編集開始（`DataOpenAsync`）**
  * 既存エンティティを編集する際は、原則として `await obj.DataOpenAsync()` を呼び出します（ワークテーブルを使う構成では `W_primaryTblName` / `W_DetailTblList` のワーク領域が初期化・複製され、編集状態／ロック状態が整えられます）
* **ワーキングメモリへの展開と編集**
  * `obj.CreateWorkingMemory(workingRaw)` で正本データ（`_rawData`）を壊さないように作業用辞書へコピーし、画面の入力項目とバインドして編集します
  * ディテールテーブル（明細）を持つエンティティの場合は、`obj.CreateWorkingDetailTables(workingSubTables)` で明細行（`DetailTables`）の作業用リストを作成して編集します
  * 明細を別エンティティ／別マネージャー（例：料理明細 `RyLibRowEntityMgr`）として扱う構成の場合は、子マネージャー側で `InitializeAsync`・`CreateNewDataObj`・行ごとの `SaveAsync`・`DeleteDataAsync` を行う形になります
* **保存（`SaveAsync`）**
  * 編集内容を反映した `workingRaw`（および `workingSubTables`）を `await obj.SaveAsync(...)` に渡します
  * 保存後は `result.Success` を確認し、既存データの更新時は必要に応じて `mgr.SetParent(obj)` で親子関係を再設定し、一覧・グリッドを再描画します
* **終了・クローズ（`DataCloseAsync` / `DisposeAsync`）**
  * 編集終了時や画面破棄（`DisposeAsync`）時に `await obj.DataCloseAsync()` を呼び出して `Opened` フラグやロック状態を戻します。未確定の新規データに対してはクローズしないよう制御を入れるのが安全です[cite: 4, 5]

### 3. 削除の流れ

* **マネージャー経由での削除（`DeleteDataAsync`）**
  * 削除は原則としてマネージャーの `await mgr.DeleteDataAsync(ids, softDelete)` を呼び出します
  * 第2引数 `softDelete` で論理削除／物理削除を指定できます（実装・画面の要件に合わせて `true` / `false` を選択します）
  * 戻り値（`NxOperationResult`）の `FailedIds` や `Success` を確認し、失敗があればメッセージを表示して、一覧／グリッドを更新します[cite: 4, 6]

### 4. 実装上のポイント・注意点

* **正本を直接書き換えない**：画面の入力バインドには `workingRaw` や作業用明細リストを使い、確定時に `SaveAsync` へ渡すことで、保存失敗やキャンセル時に正本状態（`_rawData` / `DetailTables`）が中途半端に崩れるのを防ぎます
* **保存・クローズの二重実行防止**：通信やDB処理中は `_saving` や `_closed` などのフラグで多重実行を防ぐのが安全です
* **画面／コンポーネントごとに細部の作り方が異なる場合がある**：同じ `BaseDataObj` / `BaseDataObjMgr` を使っていても、明細を `workingSubTables` でまとめて保存するか、子 `Mgr` で行単位に保存するかなど、エンティティの設計に合わせて使い分けられています[cite: 4, 5]

---

## 7. 必須モジュールと前提要素（ローカルコア）

ローカルDBでのCRUDおよびスタンドアロンシステムとして動かす際の主なモジュール・前提要素は以下の通りです[cite: 4]。

* **コア基盤クラス・属性**
  * `BaseDataObj.cs`（`BaseDataObj<TKey>` / `IBaseDataObj<TKey>` / `ISharedDataObj<TKey>`）
  * `BaseDataObjMgr.cs`（`BaseDataObjMgr<T, TKey>` / `IBaseDataObjMgr<T, TKey>` / `IsrvBaseDataObjMgr<T, TKey>` / `RecordQuery` / `Condition`）
  * `NxObjsMetaReader.cs`（`NxObjsMetaDataAttribute` / `NxObjsMetaReader`）
* **スタンドアロン利用時のスキーマ取得基盤**
  * `DatabaseSchemaProvider.cs`（`IDatabaseSchemaProvider` / `DatabaseSchemaProvider`）：PostgreSQL 側のテーブル・カラム・PK・FK情報を取得し、`ConvertedTableSchema` へ変換するプロバイダー
* **エンティティ・マネージャー実装と共通基盤**
  * `[NxObjsMetaData]` を付与した `BaseDataObj<TKey>` 派生クラスと、`BaseDataObjMgr<T, TKey>` 派生クラス（`_GenerateDataID()` の実装が必須）
  * `NxTypeMapper`、`NxOperationResult<TKey>`、`LockStatus`、`NxValidationErrorCode` / `NxOperationErrorCode`、`NxValidator<TKey>`、`ConvertedTableSchema` / `ConvertedColumnInfo` / `ForeignKeyInfo` などの共有基盤型
  * `IDbConnection`、Dapper、Npgsql（スキーマ取得時）、およびローカルDBプロバイダ（SQLite等）[cite: 4, 5, 6]