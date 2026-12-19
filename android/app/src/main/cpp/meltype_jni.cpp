// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
// Android JNI adapter for the Meltype.Native NativeAOT C ABI (meltype_ime_*).
#include <jni.h>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <limits>
#include <new>
#include <mutex>
#include <string>
#include <vector>

extern "C" {
int meltype_android_init(unsigned char* (*mozc_request)(unsigned char*));
void meltype_set_conversion_ready(void (*notify)());
void* meltype_ime_create();
unsigned char* meltype_ime_handle(void* host, unsigned char* json);
void meltype_ime_destroy(void* host);
void meltype_free(unsigned char* ptr);
unsigned char* meltype_typed_reading(unsigned char* data_directory, unsigned char* input);
unsigned char* meltype_user_dictionary(unsigned char* data_directory, unsigned char* request);
unsigned char* meltype_clipboard(unsigned char* data_directory, unsigned char* request);
}

namespace {
std::mutex init_mutex;
std::string data_dir;
// MELTYPE_DATA_DIR/AppPaths are process-global. A failed Core init cannot safely be retried
// with a different directory after the native runtime may have read the old one.
bool init_attempted = false;
// The Core calls these from its converter thread, which the JVM does not know.
JavaVM* vm = nullptr;
jobject callback_instance = nullptr;
jmethodID request_method = nullptr;
jmethodID ready_method = nullptr;

// A Kotlin exception becomes a failed request: the Core logs it and stops using Mozc after a few in a row.
void describe_callback_exception(JNIEnv* env) {
    if (!env->ExceptionCheck()) return;
    env->ExceptionDescribe();
    env->ExceptionClear();
}

struct CallbackEnvironment {
    JNIEnv* env = nullptr;
    bool attached = false;
    CallbackEnvironment() {
        if (!vm) return;
        if (vm->GetEnv(reinterpret_cast<void**>(&env), JNI_VERSION_1_6) == JNI_EDETACHED) {
            if (vm->AttachCurrentThread(&env, nullptr) == JNI_OK) attached = true;
        }
    }
    ~CallbackEnvironment() { if (attached && vm) vm->DetachCurrentThread(); }
};

jbyteArray new_utf8_array(JNIEnv* env, const unsigned char* text) {
    if (!text) return nullptr;
    const auto size = std::strlen(reinterpret_cast<const char*>(text));
    if (size > static_cast<size_t>(std::numeric_limits<jsize>::max())) return nullptr;
    auto bytes = env->NewByteArray(static_cast<jsize>(size));
    if (bytes && size > 0)
        env->SetByteArrayRegion(bytes, 0, static_cast<jsize>(size), reinterpret_cast<const jbyte*>(text));
    return bytes;
}

unsigned char* malloc_java_bytes(JNIEnv* env, jbyteArray result) {
    if (env->ExceptionCheck()) { describe_callback_exception(env); return nullptr; }
    if (!result) return nullptr;
    const jsize length = env->GetArrayLength(result);
    auto* buffer = reinterpret_cast<unsigned char*>(std::malloc(static_cast<size_t>(length) + 1u));
    if (!buffer) return nullptr;
    if (length) env->GetByteArrayRegion(result, 0, length, reinterpret_cast<jbyte*>(buffer));
    buffer[length] = 0;
    if (env->ExceptionCheck()) { describe_callback_exception(env); std::free(buffer); return nullptr; }
    return buffer;
}

// One Mozc request line in, one answer line out (src/Meltype.Core/Conversion/Engines/LineMozcEngine.cs). NULL on failure.
unsigned char* mozc_request(unsigned char* request) {
    CallbackEnvironment jni;
    if (!jni.env || !callback_instance) return nullptr;
    auto* env = jni.env;
    const auto r = new_utf8_array(env, request);
    if (env->ExceptionCheck() || !r) {
        describe_callback_exception(env);
        if (r) env->DeleteLocalRef(r);
        return nullptr;
    }
    auto result = static_cast<jbyteArray>(env->CallObjectMethod(callback_instance, request_method, r));
    auto* answer = malloc_java_bytes(env, result);
    if (result) env->DeleteLocalRef(result);
    env->DeleteLocalRef(r);
    return answer;
}

void conversion_ready() {
    CallbackEnvironment jni;
    if (!jni.env || !callback_instance) return;
    jni.env->CallVoidMethod(callback_instance, ready_method);
    describe_callback_exception(jni.env);
}

// Java Modified UTF-8 is not ordinary UTF-8 for NUL and supplementary planes.
// Byte arrays preserve the exact UTF-8 bytes produced by Kotlin.
std::vector<unsigned char> read_utf8(JNIEnv* env, jbyteArray bytes) {
    if (bytes == nullptr) return {};
    const jsize size = env->GetArrayLength(bytes);
    std::vector<unsigned char> result(static_cast<size_t>(size) + 1u, 0);
    if (size > 0) env->GetByteArrayRegion(bytes, 0, size, reinterpret_cast<jbyte*>(result.data()));
    return result;
}

jbyteArray return_utf8(JNIEnv* env, unsigned char* text) {
    if (!text) return nullptr;
    const size_t size = std::strlen(reinterpret_cast<const char*>(text));
    if (size > static_cast<size_t>(std::numeric_limits<jsize>::max())) {
        meltype_free(text);
        return nullptr;
    }
    jbyteArray result = env->NewByteArray(static_cast<jsize>(size));
    if (result && size > 0) {
        env->SetByteArrayRegion(result, 0, static_cast<jsize>(size),
                                reinterpret_cast<const jbyte*>(text));
    }
    meltype_free(text);
    return result;
}

void* as_handle(jlong handle) { return reinterpret_cast<void*>(static_cast<uintptr_t>(handle)); }
} // namespace

// One process-wide data directory, set before first access to Meltype.Config.AppPaths.
// Never switch the directory after the Core has initialized its static config.
extern "C" JNIEXPORT jboolean JNICALL
Java_app_meltype_keyboard_core_NativeApi_init(
        JNIEnv* env, jobject, jbyteArray directory, jobject callbacks) {
    if (!directory || !callbacks) return JNI_FALSE;
    const auto path = read_utf8(env, directory);
    if (env->ExceptionCheck() || path.size() <= 1) return JNI_FALSE;
    const std::string requested(reinterpret_cast<const char*>(path.data()), path.size() - 1);
    if (requested.empty() || requested.find('\0') != std::string::npos) return JNI_FALSE;
    std::lock_guard<std::mutex> guard(init_mutex);
    if (!data_dir.empty()) return data_dir == requested ? JNI_TRUE : JNI_FALSE;
    if (init_attempted) return JNI_FALSE;
    if (env->GetJavaVM(&vm) != JNI_OK) return JNI_FALSE;
    auto clazz = env->GetObjectClass(callbacks);
    if (!clazz) return JNI_FALSE;
    request_method = env->GetMethodID(clazz, "request", "([B)[B");
    if (env->ExceptionCheck() || !request_method) {
        env->ExceptionClear();
        env->DeleteLocalRef(clazz);
        return JNI_FALSE;
    }
    ready_method = env->GetMethodID(clazz, "ready", "()V");
    if (env->ExceptionCheck() || !ready_method) {
        env->ExceptionClear();
        env->DeleteLocalRef(clazz);
        return JNI_FALSE;
    }
    env->DeleteLocalRef(clazz);
    callback_instance = env->NewGlobalRef(callbacks);
    if (!callback_instance) return JNI_FALSE;
    // Environment and static Core paths may now be read by meltype_init.
    // Never retry an incomplete init with another data directory.
    init_attempted = true;
    if (setenv("MELTYPE_DATA_DIR", requested.c_str(), 1) != 0) {
        env->DeleteGlobalRef(callback_instance);
        callback_instance = nullptr;
        return JNI_FALSE;
    }
    if (meltype_android_init(mozc_request) != 1) {
        env->DeleteGlobalRef(callback_instance);
        callback_instance = nullptr;
        return JNI_FALSE;
    }
    meltype_set_conversion_ready(conversion_ready);
    data_dir = requested;
    return JNI_TRUE;
}

extern "C" JNIEXPORT jlong JNICALL
Java_app_meltype_keyboard_core_NativeApi_create(
        JNIEnv*, jobject) {
    std::lock_guard<std::mutex> guard(init_mutex);
    if (data_dir.empty()) return 0;
    return static_cast<jlong>(reinterpret_cast<uintptr_t>(meltype_ime_create()));
}

extern "C" JNIEXPORT void JNICALL
Java_app_meltype_keyboard_core_NativeApi_destroy(
        JNIEnv*, jobject, jlong host) {
    if (host) meltype_ime_destroy(as_handle(host));
}

// One event (ImeEvent JSON) in, one response (ImeOutput JSON) out, both UTF-8.
extern "C" JNIEXPORT jbyteArray JNICALL
Java_app_meltype_keyboard_core_NativeApi_handle(
        JNIEnv* env, jobject, jlong host, jbyteArray event) {
    if (!host || !event) return nullptr;
    auto json = read_utf8(env, event);
    if (env->ExceptionCheck()) return nullptr;
    return return_utf8(env, meltype_ime_handle(as_handle(host), json.data()));
}

// The settings screen may run before the keyboard has started the Core in this process. The Core fixes
// its data directory (MELTYPE_DATA_DIR) for the process on first use, so set the same directory the
// keyboard will pass to init before calling in, and refuse a different one. Returns the directory as
// NUL-terminated UTF-8, or empty on failure.
static std::vector<unsigned char> settings_data_directory(JNIEnv* env, jbyteArray directory) {
    if (!directory) return {};
    auto path = read_utf8(env, directory);
    if (env->ExceptionCheck() || path.size() <= 1) return {};
    const std::string requested(reinterpret_cast<const char*>(path.data()), path.size() - 1);
    if (requested.empty() || requested.find('\0') != std::string::npos) return {};
    std::lock_guard<std::mutex> guard(init_mutex);
    if (!data_dir.empty() && data_dir != requested) return {};
    const char* current = getenv("MELTYPE_DATA_DIR");
    if (current && requested != current) return {};
    if (!current && setenv("MELTYPE_DATA_DIR", requested.c_str(), 1) != 0) return {};
    return path;
}

// The settings screen's user dictionary: the reading as typed (romaji allowed) in, hiragana out, both UTF-8.
extern "C" JNIEXPORT jbyteArray JNICALL
Java_app_meltype_keyboard_core_NativeApi_typedReading(
        JNIEnv* env, jobject, jbyteArray directory, jbyteArray input) {
    if (!input) return nullptr;
    auto path = settings_data_directory(env, directory);
    if (path.empty()) return nullptr;
    auto text = read_utf8(env, input);
    if (env->ExceptionCheck()) return nullptr;
    return return_utf8(env, meltype_typed_reading(path.data(), text.data()));
}

// The settings screen's user dictionary: one request (JSON) in, the words and an error (JSON) out, both UTF-8.
extern "C" JNIEXPORT jbyteArray JNICALL
Java_app_meltype_keyboard_core_NativeApi_userDictionary(
        JNIEnv* env, jobject, jbyteArray directory, jbyteArray request) {
    if (!request) return nullptr;
    auto path = settings_data_directory(env, directory);
    if (path.empty()) return nullptr;
    auto json = read_utf8(env, request);
    if (env->ExceptionCheck()) return nullptr;
    return return_utf8(env, meltype_user_dictionary(path.data(), json.data()));
}

// 設定画面や定期ジョブからも使うため、IME の初期化を待たずに呼べる。
extern "C" JNIEXPORT jbyteArray JNICALL
Java_app_meltype_keyboard_core_NativeApi_clipboard(
        JNIEnv* env, jobject, jbyteArray directory, jbyteArray request) {
    if (!request) return nullptr;
    auto path = settings_data_directory(env, directory);
    if (path.empty()) return nullptr;
    auto json = read_utf8(env, request);
    if (env->ExceptionCheck()) return nullptr;
    return return_utf8(env, meltype_clipboard(path.data(), json.data()));
}
