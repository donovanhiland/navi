// Navi hides Small file on Intel Macs. These only let the Intel half of the app link.
#include "EbSvtAv1Enc.h"

EbErrorType svt_av1_enc_init_handle(EbComponentType** handle, EbSvtAv1EncConfiguration* configuration) {
    (void)configuration;
    *handle = NULL;
    return EB_ErrorInsufficientResources;
}
EbErrorType svt_av1_enc_set_parameter(EbComponentType* handle, EbSvtAv1EncConfiguration* configuration) {
    (void)handle, (void)configuration;
    return EB_ErrorBadParameter;
}
EbErrorType svt_av1_enc_parse_parameter(EbSvtAv1EncConfiguration* configuration, const char* name, const char* value) {
    (void)configuration, (void)name, (void)value;
    return EB_ErrorBadParameter;
}
EbErrorType svt_av1_enc_init(EbComponentType* handle) {
    (void)handle;
    return EB_ErrorBadParameter;
}
EbErrorType svt_av1_enc_stream_header(EbComponentType* handle, EbBufferHeaderType** stream) {
    (void)handle, (void)stream;
    return EB_ErrorBadParameter;
}
EbErrorType svt_av1_enc_stream_header_release(EbBufferHeaderType* stream) {
    (void)stream;
    return EB_ErrorNone;
}
EbErrorType svt_av1_enc_send_picture(EbComponentType* handle, EbBufferHeaderType* buffer) {
    (void)handle, (void)buffer;
    return EB_ErrorBadParameter;
}
EbErrorType svt_av1_enc_get_packet(EbComponentType* handle, EbBufferHeaderType** buffer, uint8_t done) {
    (void)handle, (void)buffer, (void)done;
    return EB_ErrorBadParameter;
}
void svt_av1_enc_release_out_buffer(EbBufferHeaderType** buffer) {
    (void)buffer;
}
EbErrorType svt_av1_enc_deinit(EbComponentType* handle) {
    (void)handle;
    return EB_ErrorNone;
}
EbErrorType svt_av1_enc_deinit_handle(EbComponentType* handle) {
    (void)handle;
    return EB_ErrorNone;
}
void svt_av1_set_log_callback(SvtAv1LogCallback callback, void* context) {
    (void)callback, (void)context;
}
