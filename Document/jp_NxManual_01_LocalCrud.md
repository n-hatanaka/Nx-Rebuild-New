# Nxアーキテクチャ マニュアル（ローカルCRUD編）

## 1. 扱えるエンティティの種類

Nxアーキテクチャ（`NxRebuild.shared`）では、データのまとまり方に応じて以下の3種類のエンティティを扱うことができます。

* **単一レコード（1テーブル・1レコード）**
  * プライマリテーブルの1レコードだけで完結するシンプルなエンティティ（ディテールテーブルなし）
* **複数レコード（1エンティティ＝複数レコードの集合）**
  * レシート（伝票ヘッダ＋複数の商品明細）や料理データ（料理名＋複数の材料データ）のように、複数の基本データの集まりを「1つのエンティティ」として扱う構成
* **複数テーブル・複数レコード**
  * 1つのエンティティが複数のテーブル・複数のレコードにまたがる構成（例：料理ヘッダ＋材料明細＋工程明細など）[span_2](start_span)[span_2](end_span)[span_3](start_span)[span_3](end_span)[span_4](start_span)[span_4](end_span)

---

## 2. エンティティの構成とスキーマ設計

複数レコード、または複数テーブル・複数レコードにまたがるエンティティを扱う場合、それらを**1つのエンティティとしてまとめるメタ情報として「プライマリテーブルに1レコード」**と、**明細データである「ディテールテーブルに1つ以上のレコード」**を持つ構成としてデータベーススキーマを設計します[span_5](start_span)[span_5](end_span)。

### プライマリテーブル（正本・メタ情報）

エンティティ全体を1つにまとめる親テーブルです[span_6](start_span)[span_6](end_span)[span_7](start_span)[span_7](end_span)。メタデータ属性（`[NxObjsMetaData]`）で各システムカラムを指定し、その他のアプリケーション固有カラムは特別な設定なしでそのまま読み込まれます[span_8](start_span)[span_8](end_span)[span_9](start_span)[span_9](end_span)。

* **主な管理項目**
  * エンティティを表す情報（ID：`IdCol`、エンティティ名：`NameCol`、データの種類：`DataTypeCol` / `NxDataType`）
  * 階層管理用項目（親データID：`ParentIDCol`）
    * UIでフォルダツリー形式のエンティティ管理・一覧表示を行う場合に使用します。UIがツリー表示をサポートしない（不要な）場合は設定しなくて問題ありません
  * テナント境界（テナントコード：`TenantCodeCol`）
  * 更新・排他ロック管理（更新日時：`UpdateAtCol`、ロック日時：`LockedAtCol`、ロックユーザー：`LockedByCol`）
  * アプリケーション固有データ（特別の設定なしで読み込み可能）[span_10](start_span)[span_10](end_span)[span_11](start_span)[span_11](end_span)[span_12](start_span)[span_12](end_span)

### ディテールテーブル（明細行）

エンティティの明細行を保持するテーブルです[span_13](start_span)[span_13](end_span)[span_14](start_span)[span_14](end_span)。1つのエンティティに対して複数のレコードを持つことができ、プライマリテーブルがこのレコード群を1つのエンティティとしてまとめる役割を果たします[span_15](start_span)[span_15](end_span)。また、ディテールテーブル自体は複数持つことが可能です[span_16](start_span)[span_16](end_span)[span_17](start_span)[span_17](end_span)。

* **必要なカラム**
  * プライマリテーブルで設定するデータID（親と紐づくID：`IdCol`）
  * テナントID（`TenantCodeCol`）
  * 明細行を一意に識別するキー（`DetailTblPKJson` で定義）
  * その他アプリケーション固有データ[span_18](start_span)[span_18](end_span)[span_19](start_span)[span_19](end_span)[span_20](start_span)[span_20](end_span)

---

## 3. メタデータ属性（`[NxObjsMetaData]`）の設定項目

`BaseDataObj<TKey>` を継承する具象クラスに `[NxObjsMetaData]` を付与して構成を定義します[span_21](start_span)[span_21](end_span)。

| プロパティ | 必須/任意 | 役割 |
| :--- | :--- | :--- |
| `PrimaryTable` | 必須 | プライマリテーブル名 |
| `PriTblPKColList` | 必須 | プライマリテーブルのPK列名配列（複合PK対応） |
| `IdCol` | 必須 | エンティティIDのカラム名 |
| `TenantCodeCol` | 必須 | テナントコードのカラム名 |
| `NameCol` | 任意 | エンティティ名のカラム名 |
| `DataTypeCol` / `DataType` | 任意 | データの種類（列がある場合は `DataTypeCol`、固定の場合は `DataType`） |
| `ParentIDCol` | 任意 | 親データIDのカラム名（**フォルダツリー表示を行うUIでのみ設定**） |
| `RootName` | 任意 | フォルダツリー表示時のルートノード名（未設定時はルートノード非生成） |
| `DetailTableList` | 任意 | ディテールテーブル名の配列（複数指定可） |
| `DetailTblPKJson` | ディテール有時は必須 | ディテールテーブルごとのPK定義（JSON形式） |
| `UpdateAtCol` / `LockedAtCol` / `LockedByCol` | 任意 | 更新日時・ロック日時・ロックユーザーのカラム名 |
| `WorkPriTable` / `WorkDtlTblList` | 任意 | 編集用ワークテーブル名（未使用時は正本と同じテーブル名を指定）[span_22](start_span)[span_22](end_span)[span_23](start_span)[span_23](end_span)[span_24](start_span)[span_24](end_span)

---

## 4. マネージャー（`BaseDataObjMgr`）の役割と使い方

エンティティのインスタンス（`BaseDataObj<TKey>`）をまとめて管理・生成・検索・削除するのがマネージャー（`BaseDataObjMgr<T, TKey>`、および `IBaseDataObjMgr` / `IsrvBaseDataObjMgr`）です[span_25](start_span)[span_25](end_span)。個別のデータ操作は各 `DataObj` が担い、**集合としての管理や一覧操作は `Mgr` が担当**します[span_26](start_span)[span_26](end_span)[span_27](start_span)[span_27](end_span)。

### 主な役割

* **エンティティ一覧の保持と取得**：読み込んだオブジェクト群を `_dataList`（`DataList`）で保持し、`Get(id)` や `BuildGetIndex()` で検索できます
* **新規オブジェクトの生成と登録**：`CreateNewDataObj(parentID)` で初期値・テナント・ユーザー・PK/FK・IDなどをセットしたインスタンスを生成し、`InsertNewDataItem(obj)` でリスト登録と親子付けを行います（フォルダ作成用の `CreateNewFolderAsync` も用意されています）
* **条件検索と取得（`RecordQuery`）**：`InitializeAsync(query)` または `_LoadRecordsAsync(query)` を通じてDBからレコードを取得します。テナント境界（`TenantCode`）や `ForeignKeys`、固定PKは自動で条件に含まれます
* **構造上の親の指定（`ForeignKeys`）**：階層構造データを扱う際、構造上の親（例：献立データ内の料理データを扱う場合の「献立ID」など）を `ForeignKeys` に設定します。設定されたキー・値はマネージャーの検索や新規オブジェクト生成、および `DataObj` 側の `BuildWhere`（対象テーブルに該当列がある場合）に反映されます
* **UIフォルダツリー用の親子付け（`ParentID` / `RootName`）**：UIでフォルダツリー表示を行う場合は、`SetParent(obj)` / `SetParentAll()` により `ParentID` から `ParentDataObj` を紐づけます（クライアント側で `RootName` 指定時はルートノードが生成されます）
* **一括削除・JSON連携・コピー受信**：`DeleteDataAsync` による順次削除（バリデーション付き）、`LoadMultipleDataAsJson` / `DistributeJsonDataAsync` によるJSON入出力、`ReceiveDataAsync` によるデータ受け渡し処理を備えています[span_28](start_span)[span_28](end_span)[span_29](start_span)[span_29](end_span)

### `RecordQuery` の具体的な使い方と注意点

検索条件・ソート・ページング・ID指定は `RecordQuery` インスタンスにまとめて渡し、`InitializeAsync(query)` または `_LoadRecordsAsync(query)` を呼び出します[span_30](start_span)[span_30](end_span)。演算子（`=`、`<>`、`>`、`<`、`>=`、`<=`、`LIKE`）は文字列で指定します[span_31](start_span)[span_31](end_span)。

var q = new RecordQuery {
    And = new List<Condition> {
        new Condition { Column = "Status", Operator = "=", Value = 1 }
    },
    Or = new List<Condition> {
        new Condition { Column = "CategoryCode", Operator = "=", Value = "A" },
        new Condition { Column = "CategoryCode", Operator = "=", Value = "B" }
    },
    TargetIds = new List<object> { 101, 102 },
    OrderBy = "Id",
    OrderDesc = false,
    PageIndex = 0,
    PageSize = 50
};

await mgr.InitializeAsync(q);[span_32](start_span)[span_32](end_span)

* **注意点（コード内コメントとの相違）**
  * クラス上部のコメント例にある `Initialize(...)` や `BuildSql(...)` は実際のメソッド名（`InitializeAsync` / `_LoadRecordsAsync` / `_BuildSql`）と異なっているため、そのままコピーして使わないよう注意してください
  * `Keyword` プロパティは `RecordQuery` 側に用意されていますが、基底の `_BuildSql` には自動SQL生成ロジックが入っていないため、キーワード検索を使いたい場合は派生クラス側で `_BuildSql` をオーバーライドして実装する必要があります
  * `Condition.Operator` には許可リスト（`=`、`<>`、`>`、`<`、`>=`、`<=`、`LIKE`）があり、`_BuildSql` 側では `Value == null` や `IS NULL` / `IS NOT NULL` にも変換対応しています[span_33](start_span)[span_33](end_span)

### 基本的な利用の流れ

1. **インスタンス化**：`DBcon`、`TenantCode`、`CurrentUserID` を渡して派生マネージャーを生成します（コンストラクタ内で `[NxObjsMetaData]` が読み込まれます）[span_34](start_span)[span_34](end_span)[span_35](start_span)[span_35](end_span)。
2. **絞り込み条件の設定（必要に応じて）**：構造上の親がある場合は `ForeignKeys`（例：`["kondate_id"] = kondateId`）を設定し、固定PKがある場合は `PrimaryPKDict` を設定します[span_36](start_span)[span_36](end_span)[span_37](start_span)[span_37](end_span)。
3. **初期化・読み込み**：`await mgr.InitializeAsync(query);` を呼び出してデータを読み込みます（コンストラクタではDBアクセスしません）[span_38](start_span)[span_38](end_span)[span_39](start_span)[span_39](end_span)。
4. **操作**：`mgr.DataList` や `mgr.Get(id)` で対象エンティティを取得して編集・保存したり、`mgr.CreateNewDataObj(...)` で新規作成したり、`mgr.DeleteDataAsync(...)` で削除したりします[span_40](start_span)[span_40](end_span)[span_41](start_span)[span_41](end_span)[span_42](start_span)[span_42](end_span)。

---

## 5. ローカルCRUDの基本操作と注意点

ここまでの構成が整うことで、**ローカルデータCRUDおよびスタンドアロンシステム開発のコアとして使用可能**になります。同期ラッパーが付く場合でも、UI側が使う基本操作はこのローカルCRUDのメソッド群がベースになります[span_43](start_span)[span_43](end_span)[span_44](start_span)[span_44](end_span)[span_45](start_span)[span_45](end_span)。

### 基本操作の流れ

* **一覧・データの読み込み**
  * マネージャーを生成し、`ForeignKeys` や `RecordQuery` を必要に応じて設定したうえで `await mgr.InitializeAsync(query)` を呼び出します
  * 読み込んだデータは `mgr.DataList` や `mgr.Get(id)` から参照できます
* **新規作成と保存**
  * `mgr.CreateNewDataObj(parentID)` で新規オブジェクトを生成します
  * 編集用の作業辞書（ワーキングメモリ）を作成し、値をセットしたうえで `await obj.SaveAsync(workingDict)` で保存します
  * 新規確定後にマネージャーの管理リストへ載せる場合は `mgr.InsertNewDataItem(obj)` を呼びます
* **既存データの編集・保存**
  * 編集開始時に `await obj.DataOpenAsync()` を呼び出し（ワークテーブル利用時はワーク領域が準備されます）、編集後に `await obj.SaveAsync(workingDict)` で保存し、終了時に `await obj.DataCloseAsync()` を呼び出します
* **削除**
  * マネージャーの `await mgr.DeleteDataAsync(ids, softDelete: false)` を呼び出して削除します[span_46](start_span)[span_46](end_span)[span_47](start_span)[span_47](end_span)[span_48](start_span)[span_48](end_span)

### 実装・利用時の重要な注意点

* **インターフェース経由でアクセスする**
  * オブジェクトやマネージャーを操作する際は、具象クラスに直接依存するのではなく、原則としてインターフェース（`IBaseDataObj<TKey>`、`IBaseDataObjMgr<T, TKey>`、および各エンティティ／マネージャー用インターフェース）経由でアクセスしてください
* **アンダースコア（`_`）付きメソッドには極力アクセスしない**
  * 本来 `protected` とすべき内部処理メソッドも、通信機能を拡張するラッパークラスから呼び出す都合上 `public` になっているものがあります
  * 先頭に `_` が付いたメソッド（例：`_SetProperties`、`_RemoveFromList`、`_LoadRecordsAsync`、`_BuildSql` 等）は内部・ラッパー向けのため、通常のアプリ／UIコードからは極力直接呼ばず、公開されている通常メソッドやインターフェースの機能を利用してください[span_49](start_span)[span_49](end_span)[span_50](start_span)[span_50](end_span)[span_51](start_span)[span_51](end_span)

---

## 6. エンティティの作成・編集・保存・削除の流れ

ローカルデータにおけるエンティティのライフサイクルは、基本的に `DataObj` と `Mgr` を組み合わせて進めます[span_52](start_span)[span_52](end_span)[span_53](start_span)[span_53](end_span)[span_54](start_span)[span_54](end_span)[span_55](start_span)[span_55](end_span)。画面やエンティティの性質によって細かい手順に違いはありますが、押さえるべき基本の流れは次の通りです[span_56](start_span)[span_56](end_span)[span_57](start_span)[span_57](end_span)[span_58](start_span)[span_58](end_span)[span_59](start_span)[span_59](end_span)。

### 1. 新規作成の流れ

新規作成には、大きく分けて「編集画面を開いてから保存するパターン」と「先にワーク領域へ仮保存してから編集画面を開くパターン」があります[span_60](start_span)[span_60](end_span)[span_61](start_span)[span_61](end_span)。

* **基本パターン（`CreateNewDataObj` → 編集 → `SaveAsync` → `InsertNewDataItem`）**
  * 一覧画面側では新規ID（`0` や `Guid.Empty` など）と `ParentID` を渡して編集画面を開きます
  * 編集画面側で `mgr.CreateNewDataObj(parentID)` を使って新規エンティティインスタンスを生成します
  * `CreateWorkingMemory(workingRaw)`（明細がある場合は `CreateWorkingDetailTables(workingSubTables)` も）で編集用メモリを作り、入力値をセットします
  * `await obj.SaveAsync(workingRaw, workingSubTables)` で保存し、成功後に `mgr.InsertNewDataItem(obj)` でマネージャーの管理リスト（および親子関係）に登録します
* **事前ワーク保存パターン（料理編集の例）**
  * 新規作成時に `CreateNewDataObj` でインスタンスを作ったあと、一時的に `SaveWorkingAsync` でワークテーブルへ仮保存してから画面編集・本保存（`SaveAsync`）へつなげる実装もあります。新規確定後に `_committed` フラグ等で二重登録や `DataCloseAsync` の扱いを制御しています[span_62](start_span)[span_62](end_span)[span_63](start_span)[span_63](end_span)[span_64](start_span)[span_64](end_span)[span_65](start_span)[span_65](end_span)

### 2. 既存データの編集・保存の流れ

* **編集開始（`DataOpenAsync`）**
  * 既存エンティティを編集する際は、原則として `await obj.DataOpenAsync()` を呼び出します（ワークテーブルを使う構成ではワーク領域が初期化・複製され、編集状態／ロック状態が整えられます）[span_66](start_span)[span_66](end_span)[span_67](start_span)[span_67](end_span)[span_68](start_span)[span_68](end_span)
* **ワーキングメモリへの展開と編集**
  * `obj.CreateWorkingMemory(workingRaw)` で正本データを壊さないように作業用辞書へコピーし、画面の入力項目とバインドして編集します
  * ディテールテーブル（明細）を持つエンティティの場合は、`CreateWorkingDetailTables(workingSubTables)` で明細行の作業用リストを作成して編集します
  * 明細を別エンティティ／別マネージャー（例：料理明細 `RyLibRowEntityMgr`）として扱う構成の場合は、子マネージャー側で `InitializeAsync`・`CreateNewDataObj`・行ごとの `SaveAsync`・`DeleteDataAsync` を行う形になります[span_69](start_span)[span_69](end_span)[span_70](start_span)[span_70](end_span)[span_71](start_span)[span_71](end_span)[span_72](start_span)[span_72](end_span)
* **保存（`SaveAsync`）**
  * 編集内容を反映した `workingRaw`（および `workingSubTables`）を `await obj.SaveAsync(...)` に渡します
  * 保存後は `result.Success` を確認し、既存データの更新時は必要に応じて `mgr.SetParent(obj)` で親子関係を再設定し、一覧・グリッドを再描画します[span_73](start_span)[span_73](end_span)[span_74](start_span)[span_74](end_span)[span_75](start_span)[span_75](end_span)
* **終了・クローズ（`DataCloseAsync` / `DisposeAsync`）**
  * 編集終了時や画面破棄（`DisposeAsync`）時に `await obj.DataCloseAsync()` を呼び出して編集フラグやロック状態を戻します。未確定の新規データに対してはクローズしないよう制御を入れるのが安全です[span_76](start_span)[span_76](end_span)[span_77](start_span)[span_77](end_span)[span_78](start_span)[span_78](end_span)

### 3. 削除の流れ

* **マネージャー経由での削除（`DeleteDataAsync`）**
  * 削除は原則としてマネージャーの `await mgr.DeleteDataAsync(ids, softDelete)` を呼び出します
  * 第2引数 `softDelete` で論理削除／物理削除を指定できます（実装・画面の要件に合わせて `true` / `false` を選択します）
  * 戻り値（`NxOperationResult`）の `FailedIds` や `Success` を確認し、失敗があればメッセージを表示して、一覧／グリッドを更新します[span_79](start_span)[span_79](end_span)[span_80](start_span)[span_80](end_span)[span_81](start_span)[span_81](end_span)

### 4. 実装上のポイント・注意点

* **正本を直接書き換えない**：画面の入力バインドには `WorkingRaw` や作業用明細リストを使い、確定時に `SaveAsync` へ渡すことで、保存失敗やキャンセル時に正本状態が中途半端に崩れるのを防ぎます
* **保存・クローズの二重実行防止**：通信やDB処理中は `_saving` や `_closed` などのフラグで多重実行を防ぐのが安全です
* **画面／コンポーネントごとに細部の作り方が異なる場合がある**：同じ `BaseDataObj` / `BaseDataObjMgr` を使っていても、明細を `WorkingSubTables` でまとめて保存するか、子 `Mgr` で行単位に保存するかなど、エンティティの設計に合わせて使い分けられています[span_82](start_span)[span_82](end_span)[span_83](start_span)[span_83](end_span)[span_84](start_span)[span_84](end_span)[span_85](start_span)[span_85](end_span)

---

## 7. 必須モジュールと前提要素（ローカルコア）

ローカルDBでのCRUDおよびスタンドアロンシステムとして動かす際の主なモジュール・前提要素は以下の通りです。

* **コア基盤クラス・属性**
  * `BaseDataObj.cs`（`BaseDataObj<TKey>` / `IBaseDataObj<TKey>` / `ISharedDataObj<TKey>`）
  * `BaseDataObjMgr.cs`（`BaseDataObjMgr<T, TKey>` / `IBaseDataObjMgr<T, TKey>` / `IsrvBaseDataObjMgr<T, TKey>` / `RecordQuery` / `Condition`）
  * `NxObjsMetaReader.cs`（`NxObjsMetaDataAttribute` / `NxObjsMetaReader`）
* **スタンドアロン利用時のスキーマ取得基盤**
  * `DatabaseSchemaProvider.cs`（`IDatabaseSchemaProvider` / `DatabaseSchemaProvider`）：PostgreSQL 側のテーブル・カラム・PK・FK情報を取得し、`ConvertedTableSchema` へ変換するプロバイダー
* **エンティティ・マネージャー実装と共通基盤**
  * `[NxObjsMetaData]` を付与した `BaseDataObj<TKey>` 派生クラスと、`BaseDataObjMgr<T, TKey>` 派生クラス（`_GenerateDataID()` の実装が必須）
  * `NxTypeMapper`、`NxOperationResult<TKey>`、`LockStatus`、`NxValidationErrorCode` / `NxOperationErrorCode`、`NxValidator<TKey>`、`ConvertedTableSchema` / `ConvertedColumnInfo` / `ForeignKeyInfo` などの共有基盤型
  * `IDbConnection`、Dapper、Npgsql（スキーマ取得時）、およびローカルDBプロバイダ（SQLite等）[span_86](start_span)[span_86](end_span)[span_87](start_span)[span_87](end_span)[span_88](start_span)[span_88](end_span)[span_89](start_span)[span_89](end_span)
