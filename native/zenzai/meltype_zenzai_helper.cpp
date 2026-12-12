// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

// Zenzai の変換ヘルパー。zenz のモデルを llama.cpp (libllama) で動かし、標準入出力で 1 行ずつ変換を頼まれる (UTF-8)。
//   meltype_zenzai_helper <モデルの .gguf> [--threads N] [--device 名前] [--backends フォルダー]
// モデルを読み込んだら READY を書く。読み込めなければ理由を標準エラーに書いて 1 で終わる。
// 要求: プロンプト (zenz の入力の形。特殊トークンの U+EE00〜 を含む) US (0x1F) 下書き。Q か標準入力の終わりで終わる。
// 応答: 答え (貪欲に生成した文字列の、終わりの印 (EOS・U+EE00〜U+EE08・改行) の手前まで)。プロンプトが長すぎれば空行。
// 計算に失敗したら、理由を標準エラーに書いて 1 で終わる (Meltype が起動し直す)。
//
// 下書き (Meltype が渡す、答えに近いはずの文字列) を検証して生成を速くする (azooKey の候補の検証と同じ)。
// 下書きを答えの続きとして並べて 1 回の batch で評価し、各位置でモデルがいちばん確からしいとするトークンと比べる。
// 一致した所までと、食い違った位置のモデルのトークンを答えにする。1 トークンずつ生成するより batch の評価が 1 トークンあたり数倍速いので、
// 下書きが当たるほど速い。答えは下書きが無いときの貪欲な生成と同じ (batch と 1 トークンずつの計算の誤差で、確率がほぼ同じトークンが入れ替わることはある)。

#include "ggml-backend.h"
#include "ggml-cpu.h"
#include "llama.h"

#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <iostream>
#include <optional>
#include <string>
#include <vector>

#ifdef _WIN32
#include <fcntl.h>
#include <io.h>
#endif

namespace {

// 生成するトークンの上限。読み (Meltype は 80 文字まで) の答えに足りる長さ
constexpr int MaxTokens = 96;

// 1 回の batch で検証する下書きのトークン数。最初と、下書きが続けて当たっている間は長く (batch の回数が減る)、
// 外れたあとに位置を合わせ直したときは短くする (下書きが外れる所は続きも外れやすく、長いと捨てる計算が増える)。当たるたびに倍にする
constexpr size_t MaxDraft = 64, ResumeDraft = 8;

// 文脈 (Meltype は 100 文字まで) と読みのプロンプト、答え、検証中の下書きが入る長さ。
// 小さいほど KV キャッシュのメモリが減る (zenz-v3.2-small で 1 トークン 36 KB)
constexpr int ContextLength = 512;

llama_context* ctx;
const llama_vocab* vocab;
// トークンが答えの終わりの印か
std::vector<bool> boundaries;
// KV キャッシュ (列 0) に入っているトークン。次の要求とプロンプトの先頭が同じなら、その分は計算し直さない
std::vector<llama_token> cached;

[[noreturn]] void Fail(const std::string& message) {
    std::cerr << message << std::endl;
    std::exit(1);
}

std::vector<llama_token> Tokenize(const std::string& text, bool special) {
    std::vector<llama_token> tokens(text.size() + 2);
    auto n = llama_tokenize(vocab, text.data(), (int32_t)text.size(), tokens.data(), (int32_t)tokens.size(), special, special);
    if (n < 0) Fail("トークンに分けられません");
    tokens.resize(n);
    return tokens;
}

std::string Piece(llama_token token) {
    char buffer[256];
    auto n = llama_token_to_piece(vocab, token, buffer, sizeof buffer, 0, true);
    return n > 0 ? std::string(buffer, n) : std::string();
}

bool IsBoundary(llama_token token) {
    if (llama_vocab_is_eog(vocab, token)) return true;
    auto piece = Piece(token);
    // U+EE00〜U+EE08 の UTF-8 は EE B8 80〜88
    for (size_t i = 0; i + 2 < piece.size(); i++)
        if ((unsigned char)piece[i] == 0xEE && (unsigned char)piece[i + 1] == 0xB8 && (unsigned char)piece[i + 2] >= 0x80 && (unsigned char)piece[i + 2] <= 0x88) return true;
    return piece.find('\n') != std::string::npos;
}

void Truncate(size_t length) {
    if (cached.size() <= length) return;
    llama_memory_seq_rm(llama_get_memory(ctx), 0, (llama_pos)length, -1);
    cached.resize(length);
}

llama_token Argmax(int32_t index) {
    const float* logits = llama_get_logits_ith(ctx, index);
    if (logits == nullptr) Fail("logits を読めません");
    return (llama_token)(std::max_element(logits, logits + llama_vocab_n_tokens(vocab)) - logits);
}

// pending (KV キャッシュの後ろにまだ入れていないトークン。1 つ以上) と draft を 1 回で評価する。
// 返すのは、pending の最後と draft の各位置の次に来る、いちばん確からしいトークン (draft.size() + 1 個)
std::vector<llama_token> Evaluate(const std::vector<llama_token>& pending, const std::vector<llama_token>& draft) {
    auto batch = llama_batch_init((int32_t)(pending.size() + draft.size()), 0, 1);
    auto add = [&](llama_token token, bool output) {
        auto i = batch.n_tokens++;
        batch.token[i] = token;
        batch.pos[i] = (llama_pos)(cached.size() + i);
        batch.n_seq_id[i] = 1;
        batch.seq_id[i][0] = 0;
        batch.logits[i] = output;
    };
    for (size_t i = 0; i < pending.size(); i++) add(pending[i], i + 1 == pending.size());
    for (auto token : draft) add(token, true);
    if (llama_decode(ctx, batch) != 0) Fail("計算に失敗しました");
    std::vector<llama_token> predicted;
    for (auto i = (int32_t)pending.size() - 1; i < batch.n_tokens; i++) predicted.push_back(Argmax(i));
    llama_batch_free(batch);
    cached.insert(cached.end(), pending.begin(), pending.end());
    cached.insert(cached.end(), draft.begin(), draft.end());
    return predicted;
}

// 下書きのうち、答えの最後の 2 トークンと同じ並びの直後の位置 (center に近い所から探す)。無ければ空。
// 下書きと答えは、同じ語の書き方 (子供 / 子ども・昼時 / 昼どき) が違うと長さがずれるので、食い違ったあとは並びで位置を合わせ直す。
// 1 トークンだけで合わせると、よく出るかな (の・に) で別の所に合ってしまう
std::optional<size_t> Anchor(const std::vector<llama_token>& draft, const std::vector<llama_token>& output, size_t center) {
    constexpr long Window = 8;
    if (output.size() < 2) return std::nullopt;
    auto at = [&](long i) { return i >= 0 && i < (long)draft.size() ? draft[i] : LLAMA_TOKEN_NULL; };
    for (long distance = 0; distance <= Window; distance++)
        for (auto i : {(long)center + distance, (long)center - distance})
            if (at(i - 1) == output[output.size() - 2] && at(i) == output.back()) return i + 1;
    return std::nullopt;
}

std::string Convert(const std::string& prompt, const std::string& draftText) {
    auto tokens = Tokenize(prompt, true);
    if (tokens.empty() || tokens.size() + MaxTokens + MaxDraft > ContextLength) return "";
    auto draft = Tokenize(draftText, false);
    // 下書きに終わりの印があれば、その手前まで (答えは終わりの印の手前までなので、印の先は検証しても使わない)
    draft.erase(std::find_if(draft.begin(), draft.end(), [](llama_token t) { return boundaries[t]; }), draft.end());

    // 前の要求とプロンプトの先頭が同じ分は KV キャッシュを使い回す。最後のトークンは、次のトークンを予測するために評価し直す
    size_t common = 0;
    while (common < cached.size() && common < tokens.size() && cached[common] == tokens[common]) common++;
    if (common == tokens.size()) common--;
    Truncate(common);
    std::vector<llama_token> pending(tokens.begin() + (long)common, tokens.end());

    std::vector<llama_token> output;
    // 答えの続きに当たる下書きの位置。食い違って位置が分からない間は空にして、下書きを検証せずに 1 トークンずつ生成する
    // (4 トークンの batch は 1 トークンの評価の 3 倍ほどかかるので、当たる見込みが低い下書きは検証しないほうが速い)
    std::optional<size_t> position = 0;
    // 位置が分からない間の、下書きのおおよその位置 (答えと同じ速さで進める)
    size_t center = 0;
    size_t length = MaxDraft;
    while (output.size() < MaxTokens) {
        std::vector<llama_token> guess;
        if (position && *position < draft.size())
            guess.assign(draft.begin() + (long)*position, draft.begin() + (long)std::min(draft.size(), *position + std::min<size_t>(length, MaxTokens - output.size())));
        auto predicted = Evaluate(pending, guess);
        size_t accepted = 0;
        while (accepted < guess.size() && predicted[accepted] == guess[accepted]) accepted++;
        output.insert(output.end(), guess.begin(), guess.begin() + (long)accepted);
        // 外れた下書きの KV キャッシュを捨てる
        Truncate(cached.size() - (guess.size() - accepted));
        if (!guess.empty()) length = accepted == guess.size() ? std::min(MaxDraft, length * 2) : ResumeDraft;
        auto next = predicted[accepted];
        if (boundaries[next] || output.size() >= MaxTokens) break;
        output.push_back(next);
        pending = {next};
        center = (position ? *position + accepted : center) + 1;
        if (position && *position + accepted < draft.size() && draft[*position + accepted] == next) position = *position + accepted + 1;
        else position = Anchor(draft, output, center);
    }
    std::string text;
    for (auto token : output) text += Piece(token);
    return text;
}

}  // namespace

int main(int argc, char** argv) {
#ifdef _WIN32
    // 改行を CR LF にしない
    _setmode(_fileno(stdin), _O_BINARY);
    _setmode(_fileno(stdout), _O_BINARY);
#endif
    if (argc < 2) Fail("使い方: meltype_zenzai_helper <モデルの .gguf> [--threads N] [--device 名前] [--backends フォルダー]");
    std::string model_path = argv[1], device_name, backends;
    int threads = 4;
    for (int i = 2; i + 1 < argc; i += 2) {
        std::string option = argv[i];
        if (option == "--threads") threads = std::atoi(argv[i + 1]);
        else if (option == "--device") device_name = argv[i + 1];
        else if (option == "--backends") backends = argv[i + 1];
        else Fail("知らない引数: " + option);
    }

    llama_log_set([](ggml_log_level level, const char* text, void*) { if (level == GGML_LOG_LEVEL_ERROR) std::fputs(text, stderr); }, nullptr);
    // 計算部分 (CPU ごとの libggml-cpu-* と GPU) は、このヘルパーの隣と、GPU 版の llama.cpp のフォルダー (--backends) から読む
    ggml_backend_load_all();
    if (!backends.empty()) ggml_backend_load_all_from_path(backends.c_str());
    llama_backend_init();

    auto model_params = llama_model_default_params();
    // zenz の前処理 (gpt2-small-japanese-char) は本家の llama.cpp に無く、読み込めない。gpt-2 に差し替えると本家でも動く (#849)
    llama_model_kv_override overrides[2] = {};
    std::strcpy(overrides[0].key, "tokenizer.ggml.pre");
    overrides[0].tag = LLAMA_KV_OVERRIDE_TYPE_STR;
    std::strcpy(overrides[0].val_str, "gpt-2");
    model_params.kv_overrides = overrides;
    ggml_backend_dev_t devices[2] = {};
    if (device_name.empty()) {
        model_params.n_gpu_layers = 0;
    } else {
        devices[0] = ggml_backend_dev_by_name(device_name.c_str());
        if (devices[0] == nullptr) Fail("GPU が見つかりません: " + device_name);
        model_params.devices = devices;
        model_params.n_gpu_layers = 999;
    }
    auto* model = llama_model_load_from_file(model_path.c_str(), model_params);
    if (model == nullptr) Fail("モデルを読み込めません: " + model_path);
    vocab = llama_model_get_vocab(model);

    auto context_params = llama_context_default_params();
    context_params.n_ctx = ContextLength;
    context_params.n_batch = ContextLength;
    context_params.n_seq_max = 1;
    context_params.n_threads = threads;
    context_params.n_threads_batch = threads;
    ctx = llama_init_from_model(model, context_params);
    if (ctx == nullptr) Fail("llama.cpp の context を作れません");

    // 計算が終わったら、次の計算を待つスレッドが CPU を使ってループしないようにする (poll 0)。ライブ変換は打鍵のたびに計算するので、
    // ループすると入力している間ずっと CPU を使う。OpenMP でビルドした llama.cpp (Windows) はこれを読まず、KMP_BLOCKTIME を読む
    if (auto* cpu = ggml_backend_dev_by_type(GGML_BACKEND_DEVICE_TYPE_CPU)) {
        auto* registry = ggml_backend_dev_backend_reg(cpu);
        auto* create = (decltype(ggml_threadpool_new)*)ggml_backend_reg_get_proc_address(registry, "ggml_threadpool_new");
        if (create != nullptr) {
            ggml_threadpool_params pool_params;
            ggml_threadpool_params_init(&pool_params, threads);
            pool_params.poll = 0;
            if (auto* pool = create(&pool_params)) llama_attach_threadpool(ctx, pool, nullptr);
        }
    }

    auto n_vocab = llama_vocab_n_tokens(vocab);
    boundaries.resize(n_vocab);
    for (llama_token token = 0; token < n_vocab; token++) boundaries[token] = IsBoundary(token);

    std::cout << "READY" << std::endl;
    std::string line;
    while (std::getline(std::cin, line)) {
        if (!line.empty() && line.back() == '\r') line.pop_back();
        if (line == "Q") break;
        auto separator = line.find('\x1f');
        auto answer = Convert(line.substr(0, separator), separator == std::string::npos ? "" : line.substr(separator + 1));
        std::cout << answer << std::endl;
    }
    return 0;
}
