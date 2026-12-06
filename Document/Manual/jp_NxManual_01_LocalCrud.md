# Nexusアーキテクチャ マニュアル（ローカルCRUD編）

## 1. 対応するエンティティ種別

Nexusアーキテクチャ（`NxRebuild.shared`）では、データのまとまり方に応じて以下の3種類のエンティティを扱えます。

* **単一レコード（1テーブル・1レコード）**：プライマリテーブルの1レコードのみで構成されるシンプルなエンティティ（明細テーブルなし）
* **複数レコード（1エンティティ ＝ 複数レコードの集合）**：1つのプライマリレコードと1つの明細テーブルで構成されるエンティティ（例：レシート［ヘッダ＋複数明細行］、料理／レシピ［料理メタデータ＋複数の食材レコード］）
* **複数テーブル・複数レコード**：1つのプライマリレコードと2つ以上の明細テーブルで構成されるエンティティ。入れ子構造も含みます（例：献立とその料理、さらに各料理の食材行／料理ヘッダ＋食材明細＋調理手順明細）。明細テーブルはすべてプライマリレコードの直接の子として扱われます。詳細は後述の「スキーマルール」を参照してください。

## 2. エンティティ構造とスキーマ設計

複数レコード、または複数テーブル・複数レコードにまたがるエンティティを扱う場合、プライマリテーブルの1レコードを全体を1つのエンティティとしてまとめるメタデータ／ヘッダ情報とし、明細テーブルの1つ以上のレコードを明細／詳細データとするデータベーススキーマを設計する必要があります。

### プライマリテーブル（権威レコード／メタデータ）

エンティティ全体を統括する親テーブルです。システム項目はメタデータ属性（`[NxObjsMetaData]`）で指定し、その他のアプリケーション固有の項目は特別な設定なしで読み込まれます。

* **主な管理項目**
* エンティティ識別・属性：ID（`IdCol` / `IdColName`）、エンティティ名（`NameCol` / `NameColName`）、データ種別（`DataTypeCol` / `DataType`）
* 階層管理項目：親データID（`ParentIDCol` / `ParentIDColName`）
* UIでエンティティ管理や一覧をフォルダツリー表示する際に使用します。UIでツリー表示に対応しない・不要な場合は設定不要です


* テナント境界：テナントコード（`TenantCodeCol`）
* 更新・排他ロック管理：更新日時（`UpdatedAtCol`）、ロック日時（`LockedAtCol`）、ロックユーザー（`LockedByCol`）
* アプリケーション固有データ：特別な設定なしで自動読み込みされます



### 明細テーブル（明細行）

エンティティの明細／行レコードを保持するテーブルです。1つのエンティティに対して複数レコードを保持でき、プライマリテーブルがこれらのレコードを1つのエンティティにまとめる役割を果たします。複数の明細テーブルにも対応しています。

* **必須項目**
* プライマリテーブルで設定したデータID（`IdCol` / `IdColName`）：プライマリテーブルと同じカラム名とし、主キー（PK）に含めます
* テナントID（`TenantCodeCol`）：プライマリテーブルと同じカラム名とし、主キー（PK）に含めます
* 各明細行を一意に識別するキー（`DetailTblPKJson` で定義）
* その他のアプリケーション固有データ



### スキーマルール（必須）

これらのルールはエンティティクラスの生成時には検証されませんが、生成されるSQLがこれらに依存しています。違反するとエラーが発生し、最悪の場合、当該エンティティ外の明細行が削除またはコピーされる恐れがあります。

1. **プライマリテーブルの主キー（PK）**：`PriTblPKColList` には `TenantCodeCol` と `IdCol` を含めます。追加の固定PKカラムも許可されます（値は `PrimaryPKDict` 経由で設定します）。プライマリテーブルの `WHERE` 句はこのリストから生成されるため、テナント分離はこれに依存します。
2. **明細テーブルの主キー（PK）**：`DetailTblPKJson` における各明細テーブルのPKには、`TenantCodeCol` と `IdCol` に加え、行を識別するカラムを含めます。親キーとして扱われるのはこの2カラムのみであり、保存時にエンティティから値が設定され、明細の削除やコピーの範囲を（`ForeignKeys` とともに）エンティティ内に限定します。いずれかがPKから欠けていると、それらのSQLがエンティティ単位に絞られなくなります。
* `ZmstEntity`：`"tan_m": ["tenant_code", "LocalCode", "tan_cd"]`
* `RyLibEntity`：`"Ry_lib_s": ["id", "tenant_code", "Ry_Code"]`


3. **同一カラム名**：すべての明細テーブルのテナントカラムおよび親IDカラムには、プライマリテーブルの `TenantCodeCol` および `IdCol` と同じ名前を使用します。
4. **ワーク明細テーブル**：別のワークテーブルを使用する場合、各ワーク明細テーブルのPKも `DetailTblPKJson` に定義します（例：`RyLibEntity` では `Ry_lib_s` と `w_Ry_Lib_s` の両方を定義）。
5. **順序と要素数**：`DetailTableList` と `WorkDtlTblList` は同じ要素数・同じ順序にします（`i` 番目の明細テーブルが `i` 番目のワークテーブルとの間でコピーされます）。
6. **ワークテーブル名**：別のワークテーブルを使わない場合は、`WorkPriTable` と `WorkDtlTblList` に `PrimaryTable` と `DetailTableList` と同じ名前を設定します。両者の名前が異なるとワークテーブル使用とみなされるため、空欄にすることは「同じ名前」と同じではありません。
7. **`ForeignKeys` カラム**：`ForeignKeys` のキーとして使うカラムはプライマリテーブルに存在する必要があります（プライマリテーブルのカラムでないキーは無視されます）。明細テーブルに対しては、そのテーブルにそのカラムが存在する場合のみ条件が追加されます。
8. **階層データはフラットに扱う**：入れ子構造を持つエンティティ（例：献立、料理、各料理の食材行）であっても、1つのプライマリテーブルとフラットな `DetailTableList` で構成します。各階層がPKに `TenantCodeCol` とルート `IdCol` を持ちます。Nxはすべての明細テーブルをプライマリレコードの直接の子として扱い、明細階層間の関連はアプリケーションデータとして各テーブルの行キーに含めます。

## 3. メタデータ属性（`[NxObjsMetaData]`）の設定

`BaseDataObj<TKey>` を継承する具象クラスに `[NxObjsMetaData]` を付与してエンティティ構造を定義します（コンストラクタで読み込まれ、`primaryTblName`、`DetailTableList`、`W_primaryTblName`、`W_DetailTblList` などのプロパティ／フィールドにマッピングされます）。

| メタデータ属性プロパティ | `BaseDataObj` プロパティ／フィールド | 必須／任意 | 役割 |
| --- | --- | --- | --- |
| `PrimaryTable` | `primaryTblName` | 必須 | プライマリテーブル名 |
| `PriTblPKColList` | `_primaryTblPKList` | 必須 | プライマリテーブルのPKカラム名配列（複合PK対応）。`TenantCodeCol` と `IdCol` を含める必要があります（「スキーマルール」参照） |
| `IdCol` | `IdColName` | 必須 | エンティティIDのカラム名 |
| `TenantCodeCol` | `TenantCodeCol` | 必須 | テナントコードのカラム名 |
| `NameCol` | `NameColName` | 任意 | エンティティ名のカラム名 |
| `DataTypeCol` / `DataType` | `DataType` | 任意 | データ種別（カラムが存在する場合は `DataTypeCol` を使用し、それ以外は固定の `DataType` を使用） |
| `ParentIDCol` | `ParentIDColName` | 任意 | 親データIDのカラム名（UIでフォルダツリーを表示する場合のみ設定） |
| `RootName` | — | 任意 | フォルダツリー表示時のルートノード名（省略時はルートノードを作成しない） |
| `DetailTableList` | `DetailTableList` | 任意 | 明細テーブル名の配列（複数指定可） |
| `DetailTblPKJson` | `_detailTblPKList` | 明細ありの場合は必須 | 明細テーブルおよびワーク明細テーブルごとのPK定義（JSON形式）。各PKに `TenantCodeCol` と `IdCol` を含める必要があります（「スキーマルール」参照） |
| `UpdatedAtCol` / `LockedAtCol` / `LockedByCol` | `UpdatedAtCol` / `LockedAtCol` / `LockedByCol` | ローカル単体利用時は任意、Web利用（保存／同期／ロック）時は必須 | 更新日時、ロック日時、ロックユーザーのカラム名。ローカル単体運用ではロックは使用しませんが、`UpdatedAtCol` はリネームや論理削除でも使用されます |
| `WorkPriTable` / `WorkDtlTblList` | `W_primaryTblName` / `W_DetailTblList` | 必須 | 作業用プライマリ／明細テーブル名。別ワークテーブルを使わない場合は `PrimaryTable` / `DetailTableList` と同じ名前を指定します（「スキーマルール」参照）。`WorkDtlTblList` は `DetailTableList` と同じ要素数・順序にする必要があります |
| `LockTimeOutSec` | `_lockTimeOutLimit` | 任意 | ロックタイムアウト秒数（デフォルト：600） |
| `InfoTable` | `InfoTbl` | 任意 | プライマリテーブルに加えて集計結果（例：栄養価合計）などを保持するテーブル |

## 4. マネージャー（`BaseDataObjMgr`）の役割と使い方

マネージャー（`BaseDataObjMgr<T, TKey>` および `IBaseDataObjMgr`、`IsrvBaseDataObjMgr`）は、エンティティインスタンス（`BaseDataObj<TKey>`）のコレクションの管理、作成、検索、削除を行います。個別のデータ操作は各 `DataObj` に属し、コレクション単位の管理や一覧操作は `Mgr` に属します。

### 主な責務

* **エンティティ一覧の保持と取得**：読み込んだオブジェクトを `_dataList`（`DataList`）に保持し、`Get(id)` や `BuildGetIndex()` による検索をサポートします。
* **新規オブジェクトの作成と登録**：`CreateNewDataObj(parentID)` で初期値、テナント、ユーザー、PK/FK、IDなどを設定したインスタンスを生成し、`InsertNewDataItem(obj)` で親リンクとともに一覧へ登録します（フォルダ作成用に `CreateNewFolderAsync` も用意されています）。
* **条件付きクエリと取得（`RecordQuery`）**：`InitializeAsync(query)` または `_LoadRecordsAsync(query)` でDBからレコードを取得します。テナント境界（`TenantCode`）と `ForeignKeys` は条件に自動付与され、`PageSize > 0` のときは `_BuildCountSql` が総件数を算出して `query.TotalCount` に格納します。
* **構造上の親の指定（`ForeignKeys`）**：階層データを扱う際、構造上の親（例：献立内の料理を扱う場合の献立ID）を `ForeignKeys` に設定します。設定したキーと値はマネージャーのクエリ、新規オブジェクト作成、および `DataObj` の `BuildWhere`（対象テーブルにそのカラムがある場合）に反映されます。キーはプライマリテーブルのカラムである必要があり、プライマリテーブルにないキーは無視されます。
* **UIフォルダツリー向けの親リンク（`ParentID` / `RootName`）**：UIでフォルダツリーを表示する際、`SetParent(obj)` / `SetParentAll()` が `ParentID` に基づいて `ParentDataObj` を紐づけます（`RootName` 指定時はクライアント側にルートノードを作成します）。
* **一括削除、JSONやり取り、コピー受信**：`DeleteDataAsync` による検証付き順次削除、`LoadMultipleDataAsJson` / `DistributeJsonDataAsync` によるJSONシリアライズ／配信、`ReceiveDataAsync` によるデータ受信を提供します。

### ヒント（UI側でのフィルタリング）

データ件数が極端に大きくならない限り、SQLや `RecordQuery` の検索条件を過度に複雑化することは避け、DBからは妥当な範囲を読み込んだうえで、UI側で `Mgr.DataList` を走査して細かい絞り込みや条件チェックを行う方が実装をシンプルに保てます。

```csharp
// 例：UI側で Mgr.DataList を走査してきめ細かく絞り込む
var filtered = mgr.DataList
    .Where(x => x.DataType == NxDataType.Normal)
    .Where(x => x.DataName.Contains(searchText, StringComparison.OrdinalIgnoreCase))
    .ToList();

```

### `RecordQuery` の使用例と生成SQL例

検索条件、対象ID、ソート、ページングを `RecordQuery` インスタンスで渡し、`InitializeAsync(query)` または `_LoadRecordsAsync(query)` に渡します。

#### 1. 基本的な使用例（AND／対象ID／ソート／ページング）

```csharp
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
// PageSize > 0 の場合、_LoadRecordsAsync が総件数を q.TotalCount に書き込む
int total = q.TotalCount;

```

`_BuildSql` が生成するSQLの例（`primaryTblName = "recipes"`、`IdColName = "id"`、`TenantCodeCol = "tenant_code"`、`ForeignKeys = { ["kondate_id"] = 10 }` の場合）：

```sql
SELECT * FROM "recipes"
WHERE 1=1
  AND "tenant_code" = @TenantCode
  AND "kondate_id" = @kondate_id
  AND "id" IN (@id0, @id1)
  AND "Status" = @Status
  AND "DeletedAt" IS NULL
ORDER BY "Id" ASC
LIMIT 50 OFFSET 0

```

`PageSize > 0` の場合、`_BuildCountSql` もページングなしのカウントクエリ（`SELECT COUNT(*) FROM "recipes" WHERE 1=1 ...`）を実行し、結果を `query.TotalCount` に格納します。

#### 2. OR条件の使用例（異なるカラム間でのOR）

`_LoadRecordsAsync` では `foreach (var c in query.Or) param[c.Column] = c.Value;` のように `Column` をキーとしたディクショナリにパラメータが格納されます。同一カラムに対して複数値を `Or` に並べるとパラメータキーが上書きされるため、異なるカラム間で `Or` を使うか、必要に応じて派生クラスで一意のパラメータ名を割り当てる方が安全です。

```csharp
// 例：異なるカラムを OR で結合（例：CategoryCode = "A" または SubCategoryCode = "B"）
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

```

生成されるSQLの例：

```sql
SELECT * FROM "recipes"
WHERE 1=1
  AND "tenant_code" = @TenantCode
  AND "Status" = @Status
  AND ("CategoryCode" = @CategoryCode OR "SubCategoryCode" = @SubCategoryCode)
ORDER BY "Id" ASC

```

#### 3. 同一カラムでのOR検索を行う派生実装例

同一カラム（例：`CategoryCode`）に対して複数の候補値でOR検索を行いたい場合は、基底の `Or` ディクショナリ（`param[c.Column]` の上書き）に頼らず、派生クラスで `_BuildSql` をオーバーライドして `@or_0`、`@or_1` のような一意のパラメータ名を出力してください。

```csharp
public class CustomRecipeMgr : BaseDataObjMgr<RecipeObj, int> {
    public CustomRecipeMgr(IDbConnection db, Guid tenantCode, Guid currUserID)
        : base(db, tenantCode, currUserID) { }

    public override int _GenerateDataID() => 0; // ID生成ロジックを実装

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

```

#### 4. 条件演算子・NULL扱い・キーワード拡張の例

```csharp
var nullCondQuery = new RecordQuery {
    And = new List<Condition> {
        // Value が null で Operator が "=" または "IS" の場合は IS NULL に変換される
        new Condition { Column = "ParentId", Operator = "=", Value = null },
        // Value が null で Operator が "<>"、"!="、または "IS NOT" の場合は IS NOT NULL に変換される
        new Condition { Column = "Code", Operator = "<>", Value = null },
        // LIKE 検索（パラメータ値にワイルドカードを含める）
        new Condition { Column = "Name", Operator = "LIKE", Value = "%curry%" }
    }
};

await mgr.InitializeAsync(nullCondQuery);

```

生成されるSQLの例：

```sql
SELECT * FROM "recipes"
WHERE 1=1
  AND "tenant_code" = @TenantCode
  AND "ParentId" IS NULL
  AND "Code" IS NOT NULL
  AND "Name" LIKE @Name

```

基底の `_BuildSql` は `Keyword` をSQL条件に変換しないため、キーワード検索が必要な場合は派生マネージャークラスで `_BuildSql` をオーバーライドしてください。

```csharp
public class KeywordRecipeMgr : BaseDataObjMgr<RecipeObj, int> {
    public KeywordRecipeMgr(IDbConnection db, Guid tenantCode, Guid currUserID)
        : base(db, tenantCode, currUserID) { }

    public override int _GenerateDataID() => 0; // ID生成ロジックを実装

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

```

### 注意事項（検証・SQLインジェクション対策・実装上の挙動）

* `Condition.Column` は `null`、空文字、または空白を含む名前を拒否し、`Operator` は許可リスト（`=`、`<>`、`>`、`<`、`>=`、`<=`、`LIKE`、`IS`、`IS NOT`、`IS NULL`、`IS NOT NULL`）に対して検証されます。
* `_BuildSql` 内の `FormatCondition` および `OrderBy` は `ValidateColumn` を呼び出し、カラムが `NxTypeMapper.HasColumn(_priymaryTableName, column)` に存在しない場合、`ArgumentException` をスローします。
* `RecordQuery.Or` で同一カラムを複数回指定すると、`_LoadRecordsAsync` が `param[c.Column] = c.Value` を代入するため、同一カラムに複数のOR条件を指定する場合は条件とパラメータの組み立て方に注意してください。

### 基本的な利用フロー

1. **インスタンス化**：`DBcon`、`TenantCode`、`CurrentUserID` を渡して派生マネージャーを生成します（コンストラクタで `[NxObjsMetaData]` が読み込まれます）。
2. **フィルタ／コンテキストキーの設定（必要な場合）**：構造上の親がある場合は `ForeignKeys`（例：`["kondate_id"] = kondateId`）を設定し、固定PKカラムがある場合は `PrimaryPKDict` を設定します。
3. **初期化と読み込み**：`await mgr.InitializeAsync(query);` を呼び出してレコードを読み込みます（コンストラクタ内でDBにアクセスしないでください）。
4. **操作**：`mgr.DataList` または `mgr.Get(id)` から対象エンティティを取得して編集・保存し、`mgr.CreateNewDataObj(...)` で新規作成、または `mgr.DeleteDataAsync(...)` で削除します。

## 5. ローカルCRUDの基本操作とガイドライン

この土台を整えることで、本アーキテクチャをローカルデータCRUDやスタンドアロンシステム開発のコアとして利用できます。後から同期ラッパーを追加する場合でも、UIは主にこれらと同じCRUDメソッドに依存します。

### 基本操作フロー

* **一覧・データの読み込み**
* マネージャーをインスタンス化し、必要に応じて `ForeignKeys` や `RecordQuery` を設定して `await mgr.InitializeAsync(query)` を呼び出します。
* 読み込んだエンティティは `mgr.DataList` または `mgr.Get(id)` から参照します。


* **新規作成と保存**
* `mgr.CreateNewDataObj(parentID)` で新規オブジェクトを作成します。
* 以前に削除されたIDの古いデータがワークテーブル（`W_primaryTblName` / `W_DetailTblList`）に残っている可能性を考慮し、ID・PK・FKを設定した後に `await obj.DataOpenAsync()` を呼び出すと、内部で古いワークデータがクリア・クリーンアップされ、きれいな状態から開始できます。
* `obj.CreateWorkingMemory(workingRaw)` で作業用ディクショナリ（ワーキングメモリ）を作成して値を設定し、`await obj.SaveAsync(workingRaw)` で保存します。
* 作成が確定したら、`mgr.InsertNewDataItem(obj)` でオブジェクトをマネージャーの一覧に登録します。


* **既存データの編集と保存**
* 編集開始時に `await obj.DataOpenAsync()` を呼び出し（ワークテーブル `W_primaryTblName` / `W_DetailTblList` を使う場合は準備が行われます）、`await obj.SaveAsync(workingRaw)` で変更を保存し、閉じる際に `await obj.DataCloseAsync()` を呼び出します。


* **削除**
* マネージャー上で `await mgr.DeleteDataAsync(ids, softDelete: false)` を呼び出します。



### 主な実装ガイドライン

* **インターフェース経由でアクセスする**：オブジェクトやマネージャーを操作する際は、可能な限り具象クラスではなくインターフェース（`IBaseDataObj<TKey>`、`IBaseDataObjMgr<T, TKey>`、および各エンティティ／マネージャー固有のインターフェース）に依存してください。
* **アンダースコア（`_`）始まりのメソッドを直接呼ばない**：本来 `protected` が望ましい内部メソッドの一部が、通信／同期ラッパークラスから呼び出せるよう `public` になっています。
* `_SetProperties`、`_RemoveFromList`、`_LoadRecordsAsync`、`_BuildSql` などの `_` 始まりのメソッドを通常のアプリケーションコードやUIコードから直接呼ばず、標準の `public` メソッドやインターフェースを使用してください。

## 6. エンティティの作成・編集・保存・削除フロー

ローカルデータのシナリオでは、`DataObj` と `Mgr` を組み合わせてエンティティのライフサイクルを制御します。画面やエンティティ設計によって細かい手順は多少異なりますが、標準的なフローは以下の通りです。

### 1. 作成フロー

作成は通常、「編集画面を開いてから保存する」か、「先に作業領域へ一時保存してから編集画面を開く」のいずれかの流れをとります。ワークテーブルを使用するエンティティ（`primaryTblName != W_primaryTblName`）では、以前に削除されたIDの古いデータがワークテーブルに残っていても、`CreateNewDataObj` でID・PK・FKを設定した後に `await obj.DataOpenAsync()` を呼ぶことで、内部で `_DeleteWorksAsync()` が呼ばれて古いワークデータがクリーンアップされ、きれいな状態から始められます。

* **標準パターン（`CreateNewDataObj` → `DataOpenAsync` → 編集 → `SaveAsync` → `InsertNewDataItem`）**
* 一覧画面が新規ID（`0` や `Guid.Empty` など）と `ParentID` を渡して編集画面を開きます。
* 編集画面は `mgr.CreateNewDataObj(parentID)` で新規エンティティを生成します。
* `await obj.DataOpenAsync()` を呼び出します（ワークテーブルがある場合は古いデータの削除／初期化が行われます。`BuildWhere` が `PrimaryPKDict` と `ForeignKeys` を参照するため、ID・PK・FKを設定した後に呼び出してください）。
* `obj.CreateWorkingMemory(workingRaw)`（明細テーブルを使う場合は `obj.CreateWorkingDetailTables(workingSubTables)` も）でワーキングメモリを準備し、入力値を設定します。
* `await obj.SaveAsync(workingRaw, workingSubTables)` で保存し、成功したら `mgr.InsertNewDataItem(obj)` でオブジェクト（および親リンク）をマネージャーに登録します。


* **ワークテーブル事前保存パターン（料理編集などの例）**
* `CreateNewDataObj` でインスタンスを生成し、`await obj.DataOpenAsync()` で作業領域を準備した後、本格的な編集や最終的な `SaveAsync` の前に `SaveWorkingAsync` でワークテーブルへ一時保存する実装もあります。その際、重複登録の防止や `DataCloseAsync` の挙動制御のために `_committed` などのフラグを使用します。



### 2. 既存データの編集と保存フロー

* **編集開始（`DataOpenAsync`）**：既存エンティティを編集する際は、まず `await obj.DataOpenAsync()` を呼び出します（ワークテーブル `W_primaryTblName` / `W_DetailTblList` を使う場合は作業データの初期化／コピーや編集／ロック状態の準備が行われます）。
* **ワーキングメモリの作成と編集**
* `obj.CreateWorkingMemory(workingRaw)` で権威データ（`_rawData`）を作業用ディクショナリにコピーし、権威データが直接書き換わらないようUIの入力欄をこちらにバインドします。
* 明細テーブルを持つエンティティでは、`obj.CreateWorkingDetailTables(workingSubTables)` で作業用明細行（`DetailTables`）を準備します。
* 明細行が別のエンティティ／マネージャーとして管理されている場合（料理明細行の `RyLibRowEntityMgr` など）は、子マネージャーを操作します（`InitializeAsync`、`CreateNewDataObj`、行ごとの `SaveAsync`、`DeleteDataAsync`）。


* **保存（`SaveAsync`）**
* 更新した `workingRaw`（および `workingSubTables`）を `await obj.SaveAsync(...)` に渡します。
* `result.Success` を確認し、既存レコードで親関係の再評価が必要な場合は `mgr.SetParent(obj)` を呼び出し、一覧／グリッドを更新します。


* **クローズ／破棄（`DataCloseAsync` / `DisposeAsync`）**：画面を閉じる際や破棄（`DisposeAsync`）する際は、`Opened` フラグやロック状態をリセットするために `await obj.DataCloseAsync()` を呼び出します（未コミットの新規レコードを閉じてしまわないようガードします）。

### 3. 削除フロー

* **マネージャー経由での削除（`DeleteDataAsync`）**
* マネージャー上で `await mgr.DeleteDataAsync(ids, softDelete)` を呼び出します。
* 要件に応じて `softDelete`（`true` / `false`）で論理削除または物理削除を指定します。
* `result.Success` および `result.FailedIds` を確認し、エラーメッセージを表示して一覧／グリッドを更新します。



### 4. 実装上のヒントと注意点

* **権威データを直接書き換えない**：UIフォームは `workingRaw` や作業用明細コレクションにバインドし、確定時に `SaveAsync` へ渡すことで、失敗やキャンセル時に権威状態（`_rawData` / `DetailTables`）へ中途半端な変更が残らないようにします。
* **二重保存／二重クローズの防止**：非同期処理やDB操作中の再入を防ぐため、`_saving` や `_closed` のようなフラグを使用します。
* **画面／エンティティによる設計のバリエーション**：エンティティによっては、明細行を `workingSubTables` でまとめて保存する場合もあれば、子マネージャー経由で1行ずつ保存する場合もあります。

## 7. 必要なモジュールと前提条件（ローカルコア）

ローカルCRUDを実行し、スタンドアロンシステムのコアとして動作させるために必要な主なモジュールと前提条件は以下の通りです。

* **コア基底クラスと属性**
* `BaseDataObj.cs`（`BaseDataObj<TKey>`、`IBaseDataObj<TKey>`、`ISharedDataObj<TKey>`）
* `BaseDataObjMgr.cs`（`BaseDataObjMgr<T, TKey>`、`IBaseDataObjMgr<T, TKey>`、`IsrvBaseDataObjMgr<T, TKey>`、`RecordQuery`、`Condition`）
* `NxObjsMetaReader.cs`（`NxObjsMetaDataAttribute`、`NxObjsMetaReader`）


* **スタンドアロン利用向けのスキーマ取得プロバイダ**
* `DatabaseSchemaProvider.cs`（`IDatabaseSchemaProvider`、`DatabaseSchemaProvider`）：PostgreSQLからテーブル、カラム、主キー、外部キーのメタデータを読み込み、`ConvertedTableSchema` に変換します。


* **エンティティ／マネージャー実装と共有型**
* `[NxObjsMetaData]` を付与した具象 `BaseDataObj<TKey>` クラスおよび具象 `BaseDataObjMgr<T, TKey>` クラス（`_GenerateDataID()` を実装）
* `NxTypeMapper`、`NxOperationResult<TKey>`、`LockStatus`、`NxValidationErrorCode`、`NxOperationErrorCode`、`NxValidator<TKey>`、`ConvertedTableSchema`、`ConvertedColumnInfo`、`ForeignKeyInfo` などの共有型


* **DB接続・ライブラリ**
* `IDbConnection`、Dapper、Npgsql（スキーマ取得用）、およびSQLiteなどのローカルデータベースプロバイダ