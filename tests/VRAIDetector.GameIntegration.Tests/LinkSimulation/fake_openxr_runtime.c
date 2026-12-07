/* A fake OpenXR runtime for the headset check tests. It speaks the loader-runtime interface the way Meta Quest Link,
 * SteamVR and Virtual Desktop do, checks every struct the app passes (type, version, size), and answers as a runtime with
 * or without a headset. It reads its behaviour from "mode.txt" beside the library ("connected", "absent" or
 * "fail-create") and writes each call to "calls.log", so several copies can run side by side. */
#define _GNU_SOURCE
#include <dlfcn.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>

typedef int32_t XrResult;
typedef uint64_t XrVersion, XrInstance, XrSystemId;
typedef void (*PFN_xrVoidFunction)(void);
typedef XrResult (*PFN_xrGetInstanceProcAddr)(XrInstance, const char *, PFN_xrVoidFunction *);
typedef struct { int32_t structType; uint32_t structVersion; size_t structSize; uint32_t minInterfaceVersion, maxInterfaceVersion; XrVersion minApiVersion, maxApiVersion; } XrNegotiateLoaderInfo;
typedef struct { int32_t structType; uint32_t structVersion; size_t structSize; uint32_t runtimeInterfaceVersion; XrVersion runtimeApiVersion; PFN_xrGetInstanceProcAddr getInstanceProcAddr; } XrNegotiateRuntimeRequest;
typedef struct { char applicationName[128]; uint32_t applicationVersion; char engineName[128]; uint32_t engineVersion; XrVersion apiVersion; } XrApplicationInfo;
typedef struct { int32_t type; const void *next; uint64_t createFlags; XrApplicationInfo applicationInfo; uint32_t enabledApiLayerCount; const char *const *enabledApiLayerNames; uint32_t enabledExtensionCount; const char *const *enabledExtensionNames; } XrInstanceCreateInfo;
typedef struct { int32_t type; const void *next; int32_t formFactor; } XrSystemGetInfo;

#define XR_MAKE_VERSION(major, minor, patch) ((((uint64_t)(major)) << 48) | (((uint64_t)(minor)) << 32) | (uint64_t)(patch))
#define XR_SUCCESS 0
#define XR_ERROR_VALIDATION_FAILURE (-1)
#define XR_ERROR_RUNTIME_FAILURE (-2)
#define XR_ERROR_API_VERSION_UNSUPPORTED (-4)
#define XR_ERROR_INITIALIZATION_FAILED (-6)
#define XR_ERROR_FUNCTION_UNSUPPORTED (-7)
#define XR_ERROR_HANDLE_INVALID (-12)
#define XR_ERROR_FORM_FACTOR_UNSUPPORTED (-34)
#define XR_ERROR_FORM_FACTOR_UNAVAILABLE (-35)

static const XrInstance kInstance = 0x5EED;
static int live_instances = 0;

static void beside_me(const char *name, char *out, size_t size) {
    Dl_info info;
    out[0] = 0;
    if (!dladdr((void *)&beside_me, &info) || !info.dli_fname) return;
    snprintf(out, size, "%s", info.dli_fname);
    char *slash = strrchr(out, '/');
    if (slash) snprintf(slash + 1, size - (size_t)(slash + 1 - out), "%s", name);
}

static void record(const char *format, ...) {
    char path[1024];
    beside_me("calls.log", path, sizeof path);
    FILE *log = fopen(path, "a");
    if (!log) return;
    va_list args;
    va_start(args, format);
    vfprintf(log, format, args);
    va_end(args);
    fputc('\n', log);
    fclose(log);
}

static int mode_is(const char *mode) {
    char path[1024], text[64] = {0};
    beside_me("mode.txt", path, sizeof path);
    FILE *file = fopen(path, "r");
    if (!file) return 0;
    size_t n = fread(text, 1, sizeof text - 1, file);
    fclose(file);
    while (n > 0 && (text[n - 1] == '\n' || text[n - 1] == '\r' || text[n - 1] == ' ')) text[--n] = 0;
    return strcmp(text, mode) == 0;
}

static XrResult fake_xrCreateInstance(const XrInstanceCreateInfo *create, XrInstance *instance) {
    if (!create || !instance || create->type != 3 || create->next || create->createFlags) return XR_ERROR_VALIDATION_FAILURE;
    if (create->enabledApiLayerCount || create->enabledExtensionCount) return XR_ERROR_VALIDATION_FAILURE;
    if (create->applicationInfo.applicationName[0] == 0 || memchr(create->applicationInfo.applicationName, 0, 128) == NULL) return XR_ERROR_VALIDATION_FAILURE;
    if ((create->applicationInfo.apiVersion >> 48) != 1) return XR_ERROR_API_VERSION_UNSUPPORTED;
    record("create %s", create->applicationInfo.applicationName);
    if (mode_is("fail-create")) return XR_ERROR_RUNTIME_FAILURE;
    live_instances++;
    *instance = kInstance;
    return XR_SUCCESS;
}

static XrResult fake_xrGetSystem(XrInstance instance, const XrSystemGetInfo *get, XrSystemId *system) {
    if (instance != kInstance || live_instances == 0) return XR_ERROR_HANDLE_INVALID;
    if (!get || !system || get->type != 4 || get->next) return XR_ERROR_VALIDATION_FAILURE;
    if (get->formFactor != 1) return XR_ERROR_FORM_FACTOR_UNSUPPORTED;
    record("get-system");
    if (mode_is("absent")) return XR_ERROR_FORM_FACTOR_UNAVAILABLE;
    *system = 1;
    return XR_SUCCESS;
}

static XrResult fake_xrDestroyInstance(XrInstance instance) {
    if (instance != kInstance || live_instances == 0) return XR_ERROR_HANDLE_INVALID;
    live_instances--;
    record("destroy");
    return XR_SUCCESS;
}

static XrResult fake_xrCreateSession(XrInstance instance, const void *info, uint64_t *session) {
    (void)instance; (void)info; (void)session;
    record("session");
    return XR_ERROR_VALIDATION_FAILURE;
}

static XrResult fake_xrGetInstanceProcAddr(XrInstance instance, const char *name, PFN_xrVoidFunction *function) {
    if (!name || !function) return XR_ERROR_VALIDATION_FAILURE;
    *function = NULL;
    if (strcmp(name, "xrCreateInstance") == 0) { *function = (PFN_xrVoidFunction)fake_xrCreateInstance; return XR_SUCCESS; }
    if (instance != kInstance) return XR_ERROR_HANDLE_INVALID;
    if (strcmp(name, "xrGetSystem") == 0) { *function = (PFN_xrVoidFunction)fake_xrGetSystem; return XR_SUCCESS; }
    if (strcmp(name, "xrDestroyInstance") == 0) { *function = (PFN_xrVoidFunction)fake_xrDestroyInstance; return XR_SUCCESS; }
    if (strcmp(name, "xrCreateSession") == 0) { *function = (PFN_xrVoidFunction)fake_xrCreateSession; return XR_SUCCESS; }
    return XR_ERROR_FUNCTION_UNSUPPORTED;
}

__attribute__((visibility("default")))
XrResult xrNegotiateLoaderRuntimeInterface(const XrNegotiateLoaderInfo *loader, XrNegotiateRuntimeRequest *request) {
    if (!loader || loader->structType != 1 || loader->structVersion != 1 || loader->structSize != sizeof *loader) return XR_ERROR_INITIALIZATION_FAILED;
    if (!request || request->structType != 3 || request->structVersion != 1 || request->structSize != sizeof *request) return XR_ERROR_INITIALIZATION_FAILED;
    if (loader->minInterfaceVersion > 1 || loader->maxInterfaceVersion < 1) return XR_ERROR_INITIALIZATION_FAILED;
    if (loader->minApiVersion > XR_MAKE_VERSION(1, 0, 0) || loader->maxApiVersion < XR_MAKE_VERSION(1, 0, 0)) return XR_ERROR_INITIALIZATION_FAILED;
    record("negotiate");
    request->runtimeInterfaceVersion = 1;
    request->runtimeApiVersion = XR_MAKE_VERSION(1, 0, 34);
    request->getInstanceProcAddr = fake_xrGetInstanceProcAddr;
    return XR_SUCCESS;
}
