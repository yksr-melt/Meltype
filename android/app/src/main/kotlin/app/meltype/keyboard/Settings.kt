// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import android.content.Context
import android.content.SharedPreferences
import app.meltype.keyboard.core.CoreConfig
import app.meltype.keyboard.core.coreDataDirectory

/**
 * 設定の保存先。値はアプリ専用の領域に残る。
 * キーボードの画面の設定（振動・絵文字）はここ（SharedPreferences）に、Core（Meltype.Core）の設定は
 * ほかの OS と同じ config.json に持つ（[CoreConfig]）。
 */
class Settings(private val context: Context) {
    private val prefs = context.getSharedPreferences("settings", Context.MODE_PRIVATE)
    private val core by lazy { CoreConfig(coreDataDirectory(context)) }

    /** 日本語入力時の Space を全角にするか（Core の設定 SpaceWidth。config.json に書く）。次に打つキーから効く。 */
    var japaneseSpaceFullWidth: Boolean
        get() = core.string(CoreConfig.SPACE_WIDTH) == CoreConfig.SPACE_WIDTH_FULL
        set(value) { core.set(CoreConfig.SPACE_WIDTH, if (value) CoreConfig.SPACE_WIDTH_FULL else CoreConfig.SPACE_WIDTH_STANDARD) }

    /** Hides emoji keys/panel when disabled. */
    var emojiEnabled: Boolean
        get() = prefs.getBoolean(KEY_EMOJI_ENABLED, false)
        set(value) { prefs.edit().putBoolean(KEY_EMOJI_ENABLED, value).apply() }

    var hapticEnabled: Boolean
        get() = prefs.getBoolean(KEY_HAPTIC_ENABLED, true)
        set(value) { prefs.edit().putBoolean(KEY_HAPTIC_ENABLED, value).apply() }

    /** ライブ変換（Core の設定 LiveConversion。config.json に書く）。次に打つキーから効く。 */
    var liveConversionEnabled: Boolean
        get() = core.boolean(CoreConfig.LIVE_CONVERSION) ?: LIVE_CONVERSION_DEFAULT
        set(value) { core.set(CoreConfig.LIVE_CONVERSION, value) }

    /** 英語 / 日本語を自動で判定するか（Core の設定 AutoDetection。config.json に書く）。 */
    var autoDetectionEnabled: Boolean
        get() = core.boolean(CoreConfig.AUTO_DETECTION) ?: AUTO_DETECTION_DEFAULT
        set(value) { core.set(CoreConfig.AUTO_DETECTION, value) }

    /** 英数状態でもローマ字を検知するか（Core の設定 DirectModeAutoDetect。config.json に書く）。 */
    var directModeAutoDetectEnabled: Boolean
        get() = core.boolean(CoreConfig.DIRECT_MODE_AUTO_DETECT) ?: DIRECT_MODE_AUTO_DETECT_DEFAULT
        set(value) { core.set(CoreConfig.DIRECT_MODE_AUTO_DETECT, value) }

    /** 確定後も文脈に合わせて直すか（Core の設定 AutoCorrectAfterCommit。config.json に書く）。 */
    var autoCorrectAfterCommitEnabled: Boolean
        get() = core.boolean(CoreConfig.AUTO_CORRECT_AFTER_COMMIT) ?: AUTO_CORRECT_AFTER_COMMIT_DEFAULT
        set(value) { core.set(CoreConfig.AUTO_CORRECT_AFTER_COMMIT, value) }

    /** / $ @ で始まる語をそのまま入力するか（Core の設定 SigilWordsDirect。config.json に書く）。 */
    var sigilWordsDirectEnabled: Boolean
        get() = core.boolean(CoreConfig.SIGIL_WORDS_DIRECT) ?: SIGIL_WORDS_DIRECT_DEFAULT
        set(value) { core.set(CoreConfig.SIGIL_WORDS_DIRECT, value) }

    /** かな + w を笑いにするか（Core の設定 LaughterAfterKana。config.json に書く）。 */
    var laughterAfterKanaEnabled: Boolean
        get() = core.boolean(CoreConfig.LAUGHTER_AFTER_KANA) ?: LAUGHTER_AFTER_KANA_DEFAULT
        set(value) { core.set(CoreConfig.LAUGHTER_AFTER_KANA, value) }

    /** 英字を主に入力するか（Core の設定 EnglishFirstInput。config.json に書く）。 */
    var englishFirstInputEnabled: Boolean
        get() = core.boolean(CoreConfig.ENGLISH_FIRST_INPUT) ?: ENGLISH_FIRST_INPUT_DEFAULT
        set(value) { core.set(CoreConfig.ENGLISH_FIRST_INPUT, value) }

    /** 入力中も変換候補をいくつか表示するか（Core の設定 ShowCandidatesWhileTyping。config.json に書く）。 */
    var showCandidatesWhileTypingEnabled: Boolean
        get() = core.boolean(CoreConfig.SHOW_CANDIDATES_WHILE_TYPING) ?: SHOW_CANDIDATES_WHILE_TYPING_DEFAULT
        set(value) { core.set(CoreConfig.SHOW_CANDIDATES_WHILE_TYPING, value) }

    /** 変換中の数字キーで候補を選ぶか（Core の設定 NumberKeysSelectCandidates。config.json に書く）。 */
    var numberKeysSelectCandidatesEnabled: Boolean
        get() = core.boolean(CoreConfig.NUMBER_KEYS_SELECT_CANDIDATES) ?: NUMBER_KEYS_SELECT_CANDIDATES_DEFAULT
        set(value) { core.set(CoreConfig.NUMBER_KEYS_SELECT_CANDIDATES, value) }

    /** Enter は見えているとおりに確定するか（Core の設定 EnterCommitsAsShown。config.json に書く）。 */
    var enterCommitsAsShownEnabled: Boolean
        get() = core.boolean(CoreConfig.ENTER_COMMITS_AS_SHOWN) ?: ENTER_COMMITS_AS_SHOWN_DEFAULT
        set(value) { core.set(CoreConfig.ENTER_COMMITS_AS_SHOWN, value) }

    /** Tab で変換するか（Core の設定 TabConversion。config.json に書く）。 */
    var tabConversionEnabled: Boolean
        get() = core.boolean(CoreConfig.TAB_CONVERSION) ?: TAB_CONVERSION_DEFAULT
        set(value) { core.set(CoreConfig.TAB_CONVERSION, value) }

    /** 変換したあとに続けて打っても確定しないか（Core の設定 ContinueAfterConversion。config.json に書く）。 */
    var continueAfterConversionEnabled: Boolean
        get() = core.boolean(CoreConfig.CONTINUE_AFTER_CONVERSION) ?: CONTINUE_AFTER_CONVERSION_DEFAULT
        set(value) { core.set(CoreConfig.CONTINUE_AFTER_CONVERSION, value) }

    /** 打ち間違いを直すか（Core の設定 CorrectTypos。config.json に書く）。 */
    var correctTyposEnabled: Boolean
        get() = core.boolean(CoreConfig.CORRECT_TYPOS) ?: CORRECT_TYPOS_DEFAULT
        set(value) { core.set(CoreConfig.CORRECT_TYPOS, value) }

    /** 英訳の候補を出すか（Core の設定 TranslationCandidates。config.json に書く）。 */
    var translationCandidatesEnabled: Boolean
        get() = core.boolean(CoreConfig.TRANSLATION_CANDIDATES) ?: TRANSLATION_CANDIDATES_DEFAULT
        set(value) { core.set(CoreConfig.TRANSLATION_CANDIDATES, value) }

    /** 子音の略入力を候補に出すか（Core の設定 ConsonantAbbreviations。config.json に書く）。 */
    var consonantAbbreviationsEnabled: Boolean
        get() = core.boolean(CoreConfig.CONSONANT_ABBREVIATIONS) ?: CONSONANT_ABBREVIATIONS_DEFAULT
        set(value) { core.set(CoreConfig.CONSONANT_ABBREVIATIONS, value) }

    /** 候補の意味を表示するか（Core の設定 ShowCandidateMeanings。config.json に書く）。 */
    var showCandidateMeaningsEnabled: Boolean
        get() = core.boolean(CoreConfig.SHOW_CANDIDATE_MEANINGS) ?: SHOW_CANDIDATE_MEANINGS_DEFAULT
        set(value) { core.set(CoreConfig.SHOW_CANDIDATE_MEANINGS, value) }

    /** 句読点の組み合わせ（Core の設定 Punctuation。config.json に書く）。 */
    var punctuationStyle: String
        get() = core.string(CoreConfig.PUNCTUATION) ?: CoreConfig.PUNCTUATION_JAPANESE
        set(value) { core.set(CoreConfig.PUNCTUATION, value) }

    /** 英字の後ろの , . も句読点にするか（Core の設定 JapanesePunctuationAfterEnglish。config.json に書く）。 */
    var japanesePunctuationAfterEnglishEnabled: Boolean
        get() = core.boolean(CoreConfig.JAPANESE_PUNCTUATION_AFTER_ENGLISH) ?: JAPANESE_PUNCTUATION_AFTER_ENGLISH_DEFAULT
        set(value) { core.set(CoreConfig.JAPANESE_PUNCTUATION_AFTER_ENGLISH, value) }

    /** かなの後ろの / の扱い（Core の設定 Slash。config.json に書く）。 */
    var slashStyle: String
        get() = core.string(CoreConfig.SLASH) ?: CoreConfig.SLASH_SLASH
        set(value) { core.set(CoreConfig.SLASH, value) }

    /** z + 記号・hjkl で記号・矢印を入れるか（Core の設定 ZSymbols。config.json に書く）。 */
    var zSymbolsEnabled: Boolean
        get() = core.boolean(CoreConfig.Z_SYMBOLS) ?: Z_SYMBOLS_DEFAULT
        set(value) { core.set(CoreConfig.Z_SYMBOLS, value) }

    /** 英単語の前後に半角スペースを入れるか（Core の設定 SpaceAroundEnglish。config.json に書く）。 */
    var spaceAroundEnglishEnabled: Boolean
        get() = core.boolean(CoreConfig.SPACE_AROUND_ENGLISH) ?: SPACE_AROUND_ENGLISH_DEFAULT
        set(value) { core.set(CoreConfig.SPACE_AROUND_ENGLISH, value) }

    /** 半角数字の前後に半角スペースを入れるか（Core の設定 SpaceAroundNumbers。config.json に書く）。 */
    var spaceAroundNumbersEnabled: Boolean
        get() = core.boolean(CoreConfig.SPACE_AROUND_NUMBERS) ?: SPACE_AROUND_NUMBERS_DEFAULT
        set(value) { core.set(CoreConfig.SPACE_AROUND_NUMBERS, value) }

    /** カッコを全角で入力するか（Core の設定 FullWidthParentheses。config.json に書く）。 */
    var fullWidthParenthesesEnabled: Boolean
        get() = core.boolean(CoreConfig.FULL_WIDTH_PARENTHESES) ?: FULL_WIDTH_PARENTHESES_DEFAULT
        set(value) { core.set(CoreConfig.FULL_WIDTH_PARENTHESES, value) }

    /** [ ] を角括弧［ ］にするか（Core の設定 SquareBrackets。config.json に書く）。 */
    var squareBracketsEnabled: Boolean
        get() = core.boolean(CoreConfig.SQUARE_BRACKETS) ?: SQUARE_BRACKETS_DEFAULT
        set(value) { core.set(CoreConfig.SQUARE_BRACKETS, value) }

    /** カッコを打ったら中にカーソルを移動するか（Core の設定 CursorIntoBrackets。config.json に書く）。 */
    var cursorIntoBracketsEnabled: Boolean
        get() = core.boolean(CoreConfig.CURSOR_INTO_BRACKETS) ?: CURSOR_INTO_BRACKETS_DEFAULT
        set(value) { core.set(CoreConfig.CURSOR_INTO_BRACKETS, value) }

    /** Esc で一段ずつ戻すか（Core の設定 EscStepsBack。config.json に書く）。 */
    var escStepsBackEnabled: Boolean
        get() = core.boolean(CoreConfig.ESC_STEPS_BACK) ?: ESC_STEPS_BACK_DEFAULT
        set(value) { core.set(CoreConfig.ESC_STEPS_BACK, value) }

    /** 変換中の Esc は選んだ文節だけをかなに戻すか（Core の設定 EscRevertsSelectedClause。config.json に書く）。 */
    var escRevertsSelectedClauseEnabled: Boolean
        get() = core.boolean(CoreConfig.ESC_REVERTS_SELECTED_CLAUSE) ?: ESC_REVERTS_SELECTED_CLAUSE_DEFAULT
        set(value) { core.set(CoreConfig.ESC_REVERTS_SELECTED_CLAUSE, value) }

    /** 変換中の F6〜F10 は選んだ文節だけに効かせるか（Core の設定 FunctionKeysAffectSelectedClause。config.json に書く）。 */
    var functionKeysAffectSelectedClauseEnabled: Boolean
        get() = core.boolean(CoreConfig.FUNCTION_KEYS_AFFECT_SELECTED_CLAUSE) ?: FUNCTION_KEYS_AFFECT_SELECTED_CLAUSE_DEFAULT
        set(value) { core.set(CoreConfig.FUNCTION_KEYS_AFFECT_SELECTED_CLAUSE, value) }

    /** Shift + Enter で選んだ文節までを確定するか（Core の設定 PartialCommit。config.json に書く）。 */
    var partialCommitEnabled: Boolean
        get() = core.boolean(CoreConfig.PARTIAL_COMMIT) ?: PARTIAL_COMMIT_DEFAULT
        set(value) { core.set(CoreConfig.PARTIAL_COMMIT, value) }

    /** 入力中のキーの役割を分けるか（Core の設定 SeparateKeyRoles。config.json に書く）。 */
    var separateKeyRolesEnabled: Boolean
        get() = core.boolean(CoreConfig.SEPARATE_KEY_ROLES) ?: SEPARATE_KEY_ROLES_DEFAULT
        set(value) { core.set(CoreConfig.SEPARATE_KEY_ROLES, value) }

    /** ユーザー学習を使うか（Core の設定 LearningEnabled。config.json に書く）。 */
    var learningEnabled: Boolean
        get() = core.boolean(CoreConfig.LEARNING_ENABLED) ?: LEARNING_ENABLED_DEFAULT
        set(value) { core.set(CoreConfig.LEARNING_ENABLED, value) }

    /** 英語 / 日本語の学習を前の文脈ごとに分けるか（Core の設定 ContextualLearning。config.json に書く）。 */
    var contextualLearningEnabled: Boolean
        get() = core.boolean(CoreConfig.CONTEXTUAL_LEARNING) ?: CONTEXTUAL_LEARNING_DEFAULT
        set(value) { core.set(CoreConfig.CONTEXTUAL_LEARNING, value) }

    /** 時計の候補のタイムゾーン（Core の設定 ClockTimeZone。config.json に書く）。 */
    var clockTimeZone: String
        get() = core.string(CoreConfig.CLOCK_TIME_ZONE) ?: CLOCK_TIME_ZONE_DEFAULT
        set(value) { core.set(CoreConfig.CLOCK_TIME_ZONE, value.trim()) }

    /** 値が変わったときの通知を受ける。呼び出し側が listener を強い参照で持つこと（保存先は弱い参照しか持たない）。 */
    fun registerChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener) =
        prefs.registerOnSharedPreferenceChangeListener(listener)

    fun unregisterChangeListener(listener: SharedPreferences.OnSharedPreferenceChangeListener) =
        prefs.unregisterOnSharedPreferenceChangeListener(listener)

    companion object {
        const val KEY_EMOJI_ENABLED = "emoji_enabled"
        const val KEY_HAPTIC_ENABLED = "haptic_enabled"

        /** config.json に LiveConversion が無いときの値（Core の Settings.LiveConversion の既定）。 */
        private const val LIVE_CONVERSION_DEFAULT = true
        private const val AUTO_DETECTION_DEFAULT = true
        private const val DIRECT_MODE_AUTO_DETECT_DEFAULT = true
        private const val AUTO_CORRECT_AFTER_COMMIT_DEFAULT = true
        private const val SIGIL_WORDS_DIRECT_DEFAULT = true
        private const val LAUGHTER_AFTER_KANA_DEFAULT = false
        private const val ENGLISH_FIRST_INPUT_DEFAULT = false
        private const val SHOW_CANDIDATES_WHILE_TYPING_DEFAULT = false
        private const val NUMBER_KEYS_SELECT_CANDIDATES_DEFAULT = true
        private const val ENTER_COMMITS_AS_SHOWN_DEFAULT = false
        private const val TAB_CONVERSION_DEFAULT = true
        private const val CONTINUE_AFTER_CONVERSION_DEFAULT = false
        private const val CORRECT_TYPOS_DEFAULT = true
        private const val TRANSLATION_CANDIDATES_DEFAULT = true
        private const val CONSONANT_ABBREVIATIONS_DEFAULT = false
        private const val SHOW_CANDIDATE_MEANINGS_DEFAULT = true
        private const val JAPANESE_PUNCTUATION_AFTER_ENGLISH_DEFAULT = false
        private const val Z_SYMBOLS_DEFAULT = true
        private const val SPACE_AROUND_ENGLISH_DEFAULT = false
        private const val SPACE_AROUND_NUMBERS_DEFAULT = false
        private const val FULL_WIDTH_PARENTHESES_DEFAULT = false
        private const val SQUARE_BRACKETS_DEFAULT = false
        private const val CURSOR_INTO_BRACKETS_DEFAULT = false
        private const val ESC_STEPS_BACK_DEFAULT = false
        private const val ESC_REVERTS_SELECTED_CLAUSE_DEFAULT = false
        private const val FUNCTION_KEYS_AFFECT_SELECTED_CLAUSE_DEFAULT = false
        private const val PARTIAL_COMMIT_DEFAULT = false
        private const val SEPARATE_KEY_ROLES_DEFAULT = false
        private const val LEARNING_ENABLED_DEFAULT = true
        private const val CONTEXTUAL_LEARNING_DEFAULT = false
        private const val CLOCK_TIME_ZONE_DEFAULT = ""
    }
}
