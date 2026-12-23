/* The start of the app's FFmpeg program, which is ffmpeg and ffprobe in one: ffprobe when the small ffprobe program
 * (ffprobe.c) started it, else ffmpeg. See one_program in scripts/build-ffmpeg.sh. */
#include <stdlib.h>

int nxf_main(int argc, char **argv); /* ffmpeg */
int nxp_main(int argc, char **argv); /* ffprobe */

int main(int argc, char **argv)
{
    return getenv("NDM_RUN_FFPROBE") ? nxp_main(argc, argv) : nxf_main(argc, argv);
}
