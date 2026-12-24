// Системное «Сейчас играет» macOS для Visor.
// С macOS 15.4 MediaRemote отвечает только программам Apple, поэтому эта библиотека грузится в системный /usr/bin/perl
// (см. Sources/SystemNowPlaying.swift) и печатает одну строку JSON: какое приложение играет, песню, позицию, скорость.
// visor_command отправляет команды воспроизведения, visor_watch сообщает о каждой перемене.
#import <AppKit/AppKit.h>
#include <dlfcn.h>

typedef void (*GetInfo)(dispatch_queue_t, void (^)(NSDictionary *));
typedef void (*GetPid)(dispatch_queue_t, void (^)(int));
typedef Boolean (*SendCommand)(int, NSDictionary *);
typedef void (*SetElapsed)(double);
static Boolean run_command(NSString *command);

static void print_now_playing(void) {
    @autoreleasepool {
        void *lib = dlopen("/System/Library/PrivateFrameworks/MediaRemote.framework/MediaRemote", RTLD_NOW);
        GetInfo info = lib ? (GetInfo)dlsym(lib, "MRMediaRemoteGetNowPlayingInfo") : NULL;
        GetPid pid = lib ? (GetPid)dlsym(lib, "MRMediaRemoteGetNowPlayingApplicationPID") : NULL;
        if (!info || !pid) { printf("{}\n"); fflush(stdout); return; }
        dispatch_queue_t queue = dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0);
        dispatch_semaphore_t done = dispatch_semaphore_create(0);
        __block int owner = 0;
        __block NSDictionary *now = nil;
        pid(queue, ^(int value) { owner = value; dispatch_semaphore_signal(done); });
        dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 2 * NSEC_PER_SEC));
        info(queue, ^(NSDictionary *value) { now = value; dispatch_semaphore_signal(done); });
        dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 2 * NSEC_PER_SEC));
        NSMutableDictionary *out = [NSMutableDictionary dictionary];
        NSString *bundle = owner > 0 ? [NSRunningApplication runningApplicationWithProcessIdentifier:owner].bundleIdentifier : nil;
        if (bundle) out[@"bundle"] = bundle;
        out[@"pid"] = @(owner);
        NSDictionary *keys = @{ @"kMRMediaRemoteNowPlayingInfoTitle": @"title", @"kMRMediaRemoteNowPlayingInfoArtist": @"artist",
                                @"kMRMediaRemoteNowPlayingInfoAlbum": @"album", @"kMRMediaRemoteNowPlayingInfoDuration": @"duration",
                                @"kMRMediaRemoteNowPlayingInfoElapsedTime": @"elapsed", @"kMRMediaRemoteNowPlayingInfoPlaybackRate": @"rate" };
        for (NSString *key in keys) {
            id value = now[key];
            if ([value isKindOfClass:[NSString class]] || [value isKindOfClass:[NSNumber class]]) out[keys[key]] = value;
        }
        NSDate *stamp = now[@"kMRMediaRemoteNowPlayingInfoTimestamp"];
        if ([stamp isKindOfClass:[NSDate class]]) out[@"timestamp"] = @(stamp.timeIntervalSince1970);
        NSData *json = [NSJSONSerialization dataWithJSONObject:out options:0 error:nil];
        printf("%s\n", json ? [[[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding] UTF8String] : "{}");
        fflush(stdout);
    }
}

void visor_now_playing(void *interp, void *cv) {
    print_now_playing();
}

// Обложка того, что сейчас играет: {"title":…,"artwork":"<base64>"}. Её отдаёт сама macOS, без интернета.
// Печатается отдельно от песни: строка слежения уходит при каждой перемене, и сотня килобайт в ней ни к чему.
void visor_artwork(void *interp, void *cv) {
    @autoreleasepool {
        void *lib = dlopen("/System/Library/PrivateFrameworks/MediaRemote.framework/MediaRemote", RTLD_NOW);
        GetInfo info = lib ? (GetInfo)dlsym(lib, "MRMediaRemoteGetNowPlayingInfo") : NULL;
        if (!info) { printf("{}\n"); fflush(stdout); return; }
        dispatch_semaphore_t done = dispatch_semaphore_create(0);
        __block NSDictionary *now = nil;
        info(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^(NSDictionary *value) { now = value; dispatch_semaphore_signal(done); });
        dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 2 * NSEC_PER_SEC));
        NSString *title = now[@"kMRMediaRemoteNowPlayingInfoTitle"];
        NSData *art = now[@"kMRMediaRemoteNowPlayingInfoArtworkData"];
        NSMutableDictionary *out = [NSMutableDictionary dictionary];
        if ([title isKindOfClass:[NSString class]]) out[@"title"] = title;
        if ([art isKindOfClass:[NSData class]] && art.length) out[@"artwork"] = [art base64EncodedStringWithOptions:0];
        NSData *json = [NSJSONSerialization dataWithJSONObject:out options:0 error:nil];
        printf("%s\n", json ? [[[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding] UTF8String] : "{}");
        fflush(stdout);
    }
}

// Слежение: строка JSON сразу после каждой перемены в «Сейчас играет» (заиграло, пауза, другая песня, другое приложение).
// Работает, пока открыт stdin: Visor закрылся, значит и этот процесс завершается.
typedef void (*Register)(dispatch_queue_t);

void visor_watch(void *interp, void *cv) {
    void *lib = dlopen("/System/Library/PrivateFrameworks/MediaRemote.framework/MediaRemote", RTLD_NOW);
    Register reg = lib ? (Register)dlsym(lib, "MRMediaRemoteRegisterForNowPlayingNotifications") : NULL;
    if (!reg) { printf("{}\n"); fflush(stdout); return; }
    reg(dispatch_get_main_queue());
    __block BOOL pending = NO;
    void (^changed)(NSNotification *) = ^(NSNotification *note) {
        // Одна перемена приходит пачкой из нескольких уведомлений: печатается одна строка.
        if (pending) return;
        pending = YES;
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 60 * NSEC_PER_MSEC), dispatch_get_main_queue(), ^{
            pending = NO;
            print_now_playing();
        });
    };
    NSArray *names = @[ @"kMRMediaRemoteNowPlayingInfoDidChangeNotification",
                        @"kMRMediaRemoteNowPlayingApplicationIsPlayingDidChangeNotification",
                        @"kMRMediaRemoteNowPlayingApplicationDidChangeNotification",
                        @"kMRMediaRemoteNowPlayingPlaybackQueueChangedNotification" ];
    for (NSString *name in names) {
        [[NSNotificationCenter defaultCenter] addObserverForName:name object:nil queue:[NSOperationQueue mainQueue] usingBlock:changed];
    }
    dispatch_source_t input = dispatch_source_create(DISPATCH_SOURCE_TYPE_READ, 0, 0, dispatch_get_main_queue());
    dispatch_source_set_event_handler(input, ^{
        // Строки из stdin это команды (toggle, next, seek:12…): без запуска отдельного процесса они доходят быстрее.
        char buffer[512];
        ssize_t count = read(0, buffer, sizeof buffer - 1);
        if (count <= 0) exit(0);
        buffer[count] = 0;
        for (NSString *line in [[NSString stringWithUTF8String:buffer] componentsSeparatedByString:@"\n"]) {
            if (line.length) run_command(line);
        }
    });
    dispatch_resume(input);
    print_now_playing();
    CFRunLoopRun();
}

// Команда тому, что играет сейчас в macOS (вкладка браузера, приложение): как кнопки в Пункте управления.
// Что делать, передаётся в переменной VISOR_MR_COMMAND: play, pause, toggle, next, previous или seek:<секунды>.

static Boolean run_command(NSString *command) {
    void *lib = dlopen("/System/Library/PrivateFrameworks/MediaRemote.framework/MediaRemote", RTLD_NOW);
    SendCommand send = lib ? (SendCommand)dlsym(lib, "MRMediaRemoteSendCommand") : NULL;
    SetElapsed seek = lib ? (SetElapsed)dlsym(lib, "MRMediaRemoteSetElapsedTime") : NULL;
    if (!send) return false;
    if ([command hasPrefix:@"seek:"]) {
        if (!seek) return false;
        seek([[command substringFromIndex:5] doubleValue]);
        return true;
    }
    NSDictionary *codes = @{ @"play": @0, @"pause": @1, @"toggle": @2, @"next": @4, @"previous": @5 };
    NSNumber *code = codes[command];
    return code ? send(code.intValue, nil) : false;
}

void visor_command(void *interp, void *cv) {
    @autoreleasepool {
        const char *raw = getenv("VISOR_MR_COMMAND");
        Boolean ok = raw ? run_command([NSString stringWithUTF8String:raw]) : false;
        // Команда уходит асинхронно: короткая пауза, чтобы процесс не завершился раньше доставки.
        [NSThread sleepForTimeInterval:0.15];
        printf(ok ? "ok\n" : "no\n");
        fflush(stdout);
    }
}
