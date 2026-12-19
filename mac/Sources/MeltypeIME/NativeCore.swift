// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

import Foundation

// libMeltypeNative.dylib (C# の Meltype.Core を NativeAOT にしたもの) の関数。src/Meltype.Core.CApi/Exports.cs と合わせる。
private typealias InitFunction = @convention(c) (UnsafePointer<CChar>?) -> Int32
private typealias CreateFunction = @convention(c) () -> UnsafeMutableRawPointer?
private typealias DestroyFunction = @convention(c) (UnsafeMutableRawPointer?) -> Void
private typealias HandleFunction = @convention(c) (UnsafeMutableRawPointer?, UnsafePointer<CChar>?) -> UnsafeMutablePointer<CChar>?
private typealias DataDirectoryFunction = @convention(c) () -> UnsafeMutablePointer<CChar>?
private typealias FreeFunction = @convention(c) (UnsafeMutableRawPointer?) -> Void
private typealias ConversionReadyCallback = @convention(c) () -> Void
private typealias SetConversionReadyFunction = @convention(c) (ConversionReadyCallback) -> Void
private typealias StartKeyCountFunction = @convention(c) () -> Void
private typealias TakeReleaseNotesFunction = @convention(c) () -> Int32
private typealias ShutdownFunction = @convention(c) () -> Void

// ---- 本体から呼ばれる関数 ----

/// 背景の変換の結果が届いた (ワーカーのスレッドで呼ばれる)。
private let conversionReadyCallback: ConversionReadyCallback = {
    DispatchQueue.main.async { MeltypeInputController.active?.refreshConversion() }
}

/// 本体の応答 (ImeOutput) のうち、Mac で使う項目。
struct ImeOutput: Decodable {
    let state: ImeState
    let result: SessionResult
}

/// 打ったら効く言語モード (表示する「あ / A」)
enum LanguageMode: String, Decodable {
    case japanese = "Japanese"
    case alphanumeric = "Alphanumeric"
}

struct ImeState: Decodable {
    let languageMode: LanguageMode
    /// 入力モードを表示する時間 (ミリ秒。0 なら出さない)
    let modeIndicatorMs: Int
}

struct SessionResult: Decodable {
    let consumed: Bool
    let commits: [TextEdit]
    let view: CompositionView?
}

/// キャレットの前の removeBefore (本体が照合済み) を消してから text を入れる
struct TextEdit: Decodable {
    let text: String
    let removeBefore: String?
    let moveCaretBack: Int?
}

struct CompositionView: Decodable {
    let text: String
    let converting: Bool
    let clauses: [String]
    let selectedClause: Int
    /// 変換中の文字の中のカーソルを、末尾から何文字 (UTF-16) 前に置くか
    let caretBack: Int
    let hint: String
    let spellingSuggestion: String?
    /// 打ったキー (見えている文字と違うときだけ)
    let typedKeys: String?
    /// 一覧に出す候補 (出さないなら nil)
    let candidates: CandidateList?
}

struct CandidateList: Decodable {
    let items: [String]
    /// 候補ごとの注記 (無ければ nil)
    let notes: [String?]
    /// 候補ごとの色見本 (#rrggbbaa。無ければ nil)
    let colors: [String?]?
    let numbered: Bool
    let selected: Int
    /// 選んでいる候補の意味。候補で meaningDelayMs 止まったら注釈に出す
    let selectedMeaning: String?
    let meaningDelayMs: Int

    init(items: [String], notes: [String?], colors: [String?]? = nil, numbered: Bool, selected: Int,
         selectedMeaning: String?, meaningDelayMs: Int) {
        self.items = items
        self.notes = notes
        self.colors = colors
        self.numbered = numbered
        self.selected = selected
        self.selectedMeaning = selectedMeaning
        self.meaningDelayMs = meaningDelayMs
    }
}

/// libMeltypeNative.dylib を読み込んで呼ぶ。Meltype.app/Contents/Frameworks に置く (build.sh)。
final class NativeCore {
    static let shared = NativeCore()

    private let library: UnsafeMutableRawPointer?
    private let initFunction: InitFunction?
    private let createFunction: CreateFunction?
    private let destroyFunction: DestroyFunction?
    private let handleFunction: HandleFunction?
    private let dataDirectoryFunction: DataDirectoryFunction?
    private let freeFunction: FreeFunction?
    private let setConversionReadyFunction: SetConversionReadyFunction?
    private let startKeyCountFunction: StartKeyCountFunction?
    private let takeReleaseNotesFunction: TakeReleaseNotesFunction?
    private let shutdownFunction: ShutdownFunction?
    // NativeCore.send はメインスレッドのみから呼ばれる前提 (ImeHost と同じ)。
    private let decoder = JSONDecoder()

    private init() {
        let path = (Bundle.main.privateFrameworksPath ?? "") + "/libMeltypeNative.dylib"
        // 初期化が終わるまで self のプロパティは使えないので、ローカルの handle から関数を探す。
        let handle = dlopen(path, RTLD_NOW)
        library = handle
        if handle == nil, let error = dlerror() {
            NSLog("Meltype: %@ を読み込めませんでした: %@", path, String(cString: error))
        }
        func symbol<T>(_ name: String, as type: T.Type) -> T? {
            guard let handle, let pointer = dlsym(handle, name) else { return nil }
            return unsafeBitCast(pointer, to: type)
        }
        initFunction = symbol("meltype_init", as: InitFunction.self)
        createFunction = symbol("meltype_ime_create", as: CreateFunction.self)
        destroyFunction = symbol("meltype_ime_destroy", as: DestroyFunction.self)
        handleFunction = symbol("meltype_ime_handle", as: HandleFunction.self)
        dataDirectoryFunction = symbol("meltype_data_directory", as: DataDirectoryFunction.self)
        freeFunction = symbol("meltype_free", as: FreeFunction.self)
        setConversionReadyFunction = symbol("meltype_set_conversion_ready", as: SetConversionReadyFunction.self)
        startKeyCountFunction = symbol("meltype_start_key_count", as: StartKeyCountFunction.self)
        takeReleaseNotesFunction = symbol("meltype_take_release_notes", as: TakeReleaseNotesFunction.self)
        shutdownFunction = symbol("meltype_shutdown", as: ShutdownFunction.self)
    }

    /// 変換エンジンを用意する。Mozc (mozc_server) (mozc/) と Zenzai (zenzai/) は Contents/Resources に置く (build.sh)。
    func initialize() {
        guard let initFunction else { return }
        let resources = Bundle.main.resourcePath ?? ""
        if resources.withCString({ initFunction($0) }) == 0 {
            NSLog("Meltype: Mozc を使えません (漢字変換はひらがなのままになります)")
        }
    }

    /// 終了する前に呼ぶ。変換エンジンを止める (Zenzai の llama-server を含む変換エンジンを止める)。
    func shutdown() {
        shutdownFunction?()
    }

    /// 変換エンジンを入力のスレッドで待たないようにする (入力欄を作る前に呼ぶ)。呼ばなければ変換は同期のまま (--self-test)。
    func startBackgroundConversion() {
        setConversionReadyFunction?(conversionReadyCallback)
    }

    /// 打鍵数を数え始める。
    func startKeyCount() {
        startKeyCountFunction?()
    }

    /// 更新したあとの初めての起動か (この版のリリースノートを見せたことにする)。
    func takeReleaseNotes() -> Bool {
        (takeReleaseNotesFunction?() ?? 0) != 0
    }

    /// 入力欄 (Input Method Kit のクライアント) ごとの本体 (ImeHost)。
    func createHost() -> UnsafeMutableRawPointer? { createFunction?() }

    func destroyHost(_ host: UnsafeMutableRawPointer?) { destroyFunction?(host) }

    /// 出来事 (ImeEvent) を送って応答を受け取る。本体が処理できなければ nil。
    func send(_ host: UnsafeMutableRawPointer?, _ event: [String: Any]) -> ImeOutput? {
        guard let handleFunction, let host else { return nil }
        // JSONSerialization.data が返す ObjC の autoreleased バッファを毎回の呼び出しで解放し、
        // RunLoop を回さない連続実行 (--self-test など) や多重呼び出し時のメモリ蓄積を防ぐ。
        return autoreleasepool {
            guard var requestData = try? JSONSerialization.data(withJSONObject: event) else { return nil }
            requestData.append(0)
            let pointer: UnsafeMutablePointer<CChar>? = requestData.withUnsafeBytes { rawBuffer in
                guard let base = rawBuffer.bindMemory(to: CChar.self).baseAddress else { return nil }
                return handleFunction(host, base)
            }
            guard let pointer else { return nil }
            defer { freeFunction?(pointer) }
            do {
                // ImeOutput は値型のみで構成されるため、decode 完了後に defer で pointer を解放しても安全。
                let responseData = Data(bytesNoCopy: pointer, count: strlen(pointer), deallocator: .none)
                return try decoder.decode(ImeOutput.self, from: responseData)
            } catch {
                NSLog("Meltype: 応答を読めませんでした: %@", String(describing: error))
                return nil
            }
        }
    }

    /// 設定・学習データ・ユーザー辞書の保存場所。
    var dataDirectory: String? {
        guard let pointer = dataDirectoryFunction?() else { return nil }
        defer { freeFunction?(pointer) }
        return String(cString: pointer)
    }
}
