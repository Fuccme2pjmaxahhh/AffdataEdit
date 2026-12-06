/* Unity owns the NV12 slot until ae_preview_write returns. */
#include <errno.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <stdbool.h>
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/buffer.h>
#include <libavutil/dict.h>

#ifdef _WIN32
#define AE_API __declspec(dllexport)
#else
#define AE_API __attribute__((visibility("default")))
#endif

enum { NVENC = 1, QUICK_SYNC, AMF, VIDEO_TOOLBOX };

typedef struct {
    AVCodecContext *codec;
    AVFormatContext *file;
    AVStream *stream;
    AVFrame *frame;
    AVPacket *packet;
    int64_t next_pts;
    bool borrow_input;
    bool header_written;
} PreviewWriter;

static int write_packets(PreviewWriter *writer)
{
    int result;
    while ((result = avcodec_receive_packet(writer->codec, writer->packet)) == 0) {
        // VideoToolbox publishes the H.264 parameter sets with its first encoded sample.
        if (!writer->header_written) {
            result = avcodec_parameters_from_context(writer->stream->codecpar, writer->codec);
            if (result >= 0) result = avformat_write_header(writer->file, NULL);
            if (result < 0) return result;
            writer->header_written = true;
        }
        av_packet_rescale_ts(writer->packet, writer->codec->time_base, writer->stream->time_base);
        writer->packet->stream_index = writer->stream->index;
        result = av_interleaved_write_frame(writer->file, writer->packet);
        av_packet_unref(writer->packet);
        if (result < 0) return result;
    }
    return result == AVERROR(EAGAIN) || result == AVERROR_EOF ? 0 : result;
}

AE_API void ae_preview_close(PreviewWriter *writer)
{
    if (!writer) return;
    avcodec_free_context(&writer->codec);
    av_frame_free(&writer->frame);
    av_packet_free(&writer->packet);
    if (writer->file) {
        avio_closep(&writer->file->pb);
        avformat_free_context(writer->file);
    }
    free(writer);
}

AE_API int ae_preview_open_quality(const char *path, int width, int height, int fps, int backend, int quality, PreviewWriter **out)
{
    *out = NULL;
    if (quality < 0 || quality > (backend == VIDEO_TOOLBOX ? 100 : 49)) return AVERROR(EINVAL);
    const char *name = NULL;
    switch (backend) {
    case NVENC: name = "h264_nvenc"; break;
    case QUICK_SYNC: name = "h264_qsv"; break;
    case AMF: name = "h264_amf"; break;
    case VIDEO_TOOLBOX: name = "h264_videotoolbox"; break;
    }
    if (!name) return AVERROR(EINVAL);
    const AVCodec *encoder = avcodec_find_encoder_by_name(name);
    if (!encoder) return AVERROR_ENCODER_NOT_FOUND;
    PreviewWriter *writer = calloc(1, sizeof(*writer));
    if (!writer) return AVERROR(ENOMEM);

    int result = avformat_alloc_output_context2(&writer->file, NULL, "mp4", path);
    if (result < 0) goto fail;
    writer->stream = avformat_new_stream(writer->file, NULL);
    writer->codec = avcodec_alloc_context3(encoder);
    writer->frame = av_frame_alloc();
    writer->packet = av_packet_alloc();
    if (!writer->stream || !writer->codec || !writer->frame || !writer->packet) {
        result = AVERROR(ENOMEM);
        goto fail;
    }

    AVCodecContext *codec = writer->codec;
    codec->pix_fmt = AV_PIX_FMT_NV12;
    codec->width = width;
    codec->height = height;
    codec->time_base = (AVRational){1, fps};
    codec->framerate = (AVRational){fps, 1};
    codec->colorspace = AVCOL_SPC_BT709;
    codec->color_range = AVCOL_RANGE_MPEG;
    writer->borrow_input = backend == NVENC;
    if (writer->file->oformat->flags & AVFMT_GLOBALHEADER) codec->flags |= AV_CODEC_FLAG_GLOBAL_HEADER;

    AVDictionary *options = NULL;
    if (backend == NVENC) {
        codec->bit_rate = 0;
        codec->gop_size = -1;
        result = av_dict_set(&options, "preset", "p4", 0);
        if (result >= 0) result = av_dict_set(&options, "rc", "vbr", 0);
        if (result >= 0) result = av_dict_set_int(&options, "cq", quality, 0);
    } else if (backend == QUICK_SYNC) {
        codec->global_quality = quality;
    } else if (backend == AMF) {
        result = av_dict_set(&options, "rc", "cqp", 0);
        if (result >= 0) result = av_dict_set_int(&options, "qp_i", quality, 0);
        if (result >= 0) result = av_dict_set_int(&options, "qp_p", quality + 2, 0);
    } else {
        if (quality == 0) codec->bit_rate = 16000000;
        else codec->global_quality = quality;
        result = av_dict_set(&options, "allow_sw", "0", 0);
    }
    if (result >= 0) result = avcodec_open2(codec, encoder, &options);
    av_dict_free(&options);
    if (result < 0) goto fail;

    writer->stream->time_base = codec->time_base;
    writer->stream->avg_frame_rate = codec->framerate;
    result = avio_open(&writer->file->pb, path, AVIO_FLAG_WRITE);
    if (result < 0) goto fail;

    writer->frame->format = codec->pix_fmt;
    writer->frame->width = width;
    writer->frame->height = height;
    writer->frame->colorspace = codec->colorspace;
    writer->frame->color_range = codec->color_range;
    *out = writer;
    return 0;
fail:
    ae_preview_close(writer);
    return result;
}

static void release_borrowed(void *unused, uint8_t *pixels)
{
    (void)unused;
    (void)pixels;
}

AE_API int ae_preview_open(const char *path, int width, int height, int fps, int backend, PreviewWriter **out)
{
    return ae_preview_open_quality(path, width, height, fps, backend, backend == VIDEO_TOOLBOX ? 0 : 18, out);
}

AE_API int ae_preview_write(PreviewWriter *writer, uint8_t *pixels, int size)
{
    AVFrame *frame = writer->frame;
    int64_t luma_size = (int64_t)frame->width * frame->height;
    if (luma_size + luma_size / 2 != size) return AVERROR(EINVAL);

    if (writer->borrow_input) {
        frame->buf[0] = av_buffer_create(pixels, size, release_borrowed, NULL, AV_BUFFER_FLAG_READONLY);
        if (!frame->buf[0]) return AVERROR(ENOMEM);
        frame->data[0] = pixels;
        frame->data[1] = pixels + luma_size;
        frame->linesize[0] = frame->linesize[1] = frame->width;
    } else {
        // Asynchronous encoders can retain input after submit. Only reuse buffers whose last reference is ours.
        if (!av_frame_is_writable(frame)) {
            av_frame_unref(frame);
            frame->width = writer->codec->width;
            frame->height = writer->codec->height;
            frame->format = writer->codec->pix_fmt;
            frame->colorspace = writer->codec->colorspace;
            frame->color_range = writer->codec->color_range;
            int result = av_frame_get_buffer(frame, 64);
            if (result < 0) return result;
        }
        for (int plane = 0; plane < 2; ++plane) {
            int rows = plane ? frame->height / 2 : frame->height;
            const uint8_t *src = pixels + (plane ? luma_size : 0);
            if (frame->linesize[plane] == frame->width)
                memcpy(frame->data[plane], src, (size_t)rows * frame->width);
            else for (int y = 0; y < rows; ++y)
                memcpy(frame->data[plane] + (size_t)y * frame->linesize[plane], src + (size_t)y * frame->width, frame->width);
        }
    }
    frame->pts = writer->next_pts++;
    frame->duration = 1;
    int result = avcodec_send_frame(writer->codec, frame);
    if (result >= 0) result = write_packets(writer);
    if (!writer->borrow_input) return result;
    /* System-memory NVENC uploads synchronously. Tear down before returning the
       slot to Unity if a driver/library ever retains the caller's storage. */
    if (av_buffer_get_ref_count(frame->buf[0]) != 1) {
        avcodec_free_context(&writer->codec);
        result = AVERROR(ENOSYS);
    }
    av_buffer_unref(&frame->buf[0]);
    frame->data[0] = frame->data[1] = NULL;
    return result;
}

AE_API int ae_preview_finish(PreviewWriter *writer)
{
    int result = avcodec_send_frame(writer->codec, NULL);
    if (result >= 0) result = write_packets(writer);
    if (result >= 0 && !writer->header_written) result = AVERROR_INVALIDDATA;
    if (result >= 0) result = av_write_trailer(writer->file);
    int close_result = avio_closep(&writer->file->pb);
    return result < 0 ? result : close_result;
}

