// taiko_don.c: 2D coupled double-head circular membrane PDE simulation of a nagado-daiko drumhead.
// Compile & run: gcc -O3 -lm taiko_don.c -o /tmp/taiko_don && /tmp/taiko_don don.wav
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define SR 48000
#define N 25
#define CX 12
#define CY 12
#define RAD 11.2
#define DUR_SEC 0.72
#define NSAMP ((int)(SR * DUR_SEC))

static int inside[N][N];
static double u1[N][N], u1_p[N][N], u1_n[N][N];
static double u2[N][N], u2_p[N][N], u2_n[N][N];
static double mallet_w[N][N];
static double micL_w[N][N], micR_w[N][N];

static void write_wav_stereo(const char *path, const double *L, const double *R, int n) {
    FILE *f = fopen(path, "wb");
    if (!f) { perror("fopen"); exit(1); }
    uint32_t data_bytes = (uint32_t)(n * 2 * 2);
    uint32_t riff_size = 36 + data_bytes;
    uint16_t audio_fmt = 1, ch = 2, bits = 16, align = 4;
    uint32_t sr = SR, byte_rate = SR * 4, fmt_size = 16;
    fwrite("RIFF", 1, 4, f); fwrite(&riff_size, 4, 1, f); fwrite("WAVE", 1, 4, f);
    fwrite("fmt ", 1, 4, f); fwrite(&fmt_size, 4, 1, f); fwrite(&audio_fmt, 2, 1, f);
    fwrite(&ch, 2, 1, f); fwrite(&sr, 4, 1, f); fwrite(&byte_rate, 4, 1, f);
    fwrite(&align, 2, 1, f); fwrite(&bits, 2, 1, f);
    fwrite("data", 1, 4, f); fwrite(&data_bytes, 4, 1, f);
    for (int i = 0; i < n; i++) {
        double l = L[i], r = R[i];
        if (l > 1.0) l = 1.0; if (l < -1.0) l = -1.0;
        if (r > 1.0) r = 1.0; if (r < -1.0) r = -1.0;
        int16_t sl = (int16_t)(l * 32000.0);
        int16_t sr_s = (int16_t)(r * 32000.0);
        fwrite(&sl, 2, 1, f);
        fwrite(&sr_s, 2, 1, f);
    }
    fclose(f);
}

int main(int argc, char **argv) {
    const char *out_path = (argc > 1) ? argv[1] : "don.wav";
    int n_inside = 0;
    double mx = CX + 3.2, my = CY + 1.8; // realistic off-center bachi strike (excites asymmetric modes!)
    double mLx = CX - 4.2, mLy = CY + 2.8; // off-center stereo mic L
    double mRx = CX + 2.6, mRy = CY - 4.4; // off-center stereo mic R
    for (int y = 0; y < N; y++) {
        for (int x = 0; x < N; x++) {
            double dx = x - CX, dy = y - CY;
            if (dx * dx + dy * dy <= RAD * RAD) {
                inside[y][x] = 1;
                n_inside++;
                double md2 = (x - mx) * (x - mx) + (y - my) * (y - my);
                mallet_w[y][x] = exp(-md2 / (2.0 * 1.5 * 1.5));
                double dL2 = (x - mLx) * (x - mLx) + (y - mLy) * (y - mLy);
                double dR2 = (x - mRx) * (x - mRx) + (y - mRy) * (y - mRy);
                micL_w[y][x] = exp(-dL2 / (2.0 * 3.2 * 3.2));
                micR_w[y][x] = exp(-dR2 / (2.0 * 3.2 * 3.2));
            }
        }
    }

    // Physical parameters for a taut arcade nagado-daiko:
    // Front head ~125 Hz, back head ~117 Hz, air cavity couples them; subtle tension bend (no boing!).
    const double lam1_0 = 0.080;
    const double lam2_0 = 0.075;
    const double g0_1 = 0.00014, g1_1 = 0.0012; // cowhide global + HF damping
    const double g0_2 = 0.00012, g1_2 = 0.0016;
    const double k_air = 0.00014;               // barrel air cavity coupling
    const double beta_nl = 0.008;               // subtle realistic skin tension (zero synth boing)
    const int strike_len = (int)(0.0009 * SR);  // 0.9 ms crisp hardwood bachi impact

    double *rawL = calloc(NSAMP, sizeof(double));
    double *rawR = calloc(NSAMP, sizeof(double));
    double *L = calloc(NSAMP, sizeof(double));
    double *R = calloc(NSAMP, sizeof(double));

    // Simple deterministic PRNG for leather-on-wood strike grain
    uint32_t rng = 0x13579BDFu;
    double lp_n = 0.0, lp_s = 0.0;

    for (int n = 0; n < NSAMP; n++) {
        // Compute mean displacements (air cavity) and strain energy (nonlinear tension)
        double mean1 = 0.0, mean2 = 0.0, e1 = 0.0, e2 = 0.0;
        for (int y = 1; y < N - 1; y++) {
            for (int x = 1; x < N - 1; x++) {
                if (!inside[y][x]) continue;
                double v1 = u1[y][x], v2 = u2[y][x];
                mean1 += v1; mean2 += v2;
                e1 += v1 * v1; e2 += v2 * v2;
            }
        }
        mean1 /= n_inside; mean2 /= n_inside;
        e1 /= n_inside; e2 /= n_inside;

        double l1sq = lam1_0 * lam1_0 * (1.0 + beta_nl * e1);
        double l2sq = lam2_0 * lam2_0 * (1.0 + beta_nl * e2);
        if (l1sq > 0.30) l1sq = 0.30;
        if (l2sq > 0.30) l2sq = 0.30;

        double p_air = k_air * (mean1 - mean2);
        double force = (n < strike_len) ? sin(M_PI * (double)n / strike_len) : 0.0;
        // Slight crisp bachi contact edge
        force = force * force * 0.42;

        double out_frontL = 0.0, out_frontR = 0.0, out_omni = 0.0, out_back = 0.0;
        for (int y = 1; y < N - 1; y++) {
            for (int x = 1; x < N - 1; x++) {
                if (!inside[y][x]) continue;
                double lap1 = u1[y][x-1] + u1[y][x+1] + u1[y-1][x] + u1[y+1][x] - 4.0 * u1[y][x];
                double lap1_p = u1_p[y][x-1] + u1_p[y][x+1] + u1_p[y-1][x] + u1_p[y+1][x] - 4.0 * u1_p[y][x];
                double lap2 = u2[y][x-1] + u2[y][x+1] + u2[y-1][x] + u2[y+1][x] - 4.0 * u2[y][x];
                double lap2_p = u2_p[y][x-1] + u2_p[y][x+1] + u2_p[y-1][x] + u2_p[y+1][x] - 4.0 * u2_p[y][x];

                double f1 = force * mallet_w[y][x] - p_air;
                double f2 = p_air;

                u1_n[y][x] = (2.0 * u1[y][x] - (1.0 - g0_1) * u1_p[y][x]
                              + l1sq * lap1 + g1_1 * (lap1 - lap1_p) + f1) / (1.0 + g0_1);
                u2_n[y][x] = (2.0 * u2[y][x] - (1.0 - g0_2) * u2_p[y][x]
                              + l2sq * lap2 + g1_2 * (lap2 - lap2_p) + f2) / (1.0 + g0_2);

                double vel1 = u1_n[y][x] - u1[y][x];
                double vel2 = u2_n[y][x] - u2[y][x];
                out_frontL += vel1 * micL_w[y][x];
                out_frontR += vel1 * micR_w[y][x];
                out_omni += vel1;
                out_back += vel2 * (0.5 * (micL_w[y][x] + micR_w[y][x]));
            }
        }

        // Rotate buffers
        memcpy(u1_p, u1, sizeof(u1)); memcpy(u1, u1_n, sizeof(u1));
        memcpy(u2_p, u2, sizeof(u2)); memcpy(u2, u2_n, sizeof(u2));

        // Crisp organic bachi-on-cowhide leather slap at initial contact (0..10ms)
        rng = rng * 1664525u + 1013904223u;
        double wn = ((double)(rng >> 9) / 4194304.0) - 1.0;
        lp_n += 0.52 * (wn - lp_n);
        lp_s += 0.12 * (wn - lp_s);
        double slap_env = exp(-(double)n / (0.0045 * SR));
        double slap = (lp_n - lp_s) * slap_env * 0.72;

        // Combine off-center front mic (all asymmetric modes!) + omni low radiation + back head
        rawL[n] = (out_frontL * 0.14) + (out_omni * 0.008) + (out_back * 0.07) + slap;
        rawR[n] = (out_frontR * 0.14) + (out_omni * 0.008) + (out_back * 0.07) + slap;
    }

    // High-pass at ~38 Hz + subtle wooden studio early reflections + warm normalization
    double hp_xL = 0.0, hp_yL = 0.0, hp_xR = 0.0, hp_yR = 0.0;
    const double hp_a = 0.9950;
    double peak = 1e-9;
    for (int n = 0; n < NSAMP; n++) {
        double xL = rawL[n], xR = rawR[n];
        double yL = hp_a * (hp_yL + xL - hp_xL);
        double yR = hp_a * (hp_yR + xR - hp_xR);
        hp_xL = xL; hp_yL = yL; rawL[n] = yL;
        hp_xR = xR; hp_yR = yR; rawR[n] = yR;
    }
    int dL1 = (int)(0.0058 * SR), dR1 = (int)(0.0089 * SR);
    int dL2 = (int)(0.0142 * SR), dR2 = (int)(0.0197 * SR);
    for (int n = 0; n < NSAMP; n++) {
        double el = (n >= dL1 ? rawR[n - dL1] * 0.16 : 0.0) + (n >= dL2 ? rawL[n - dL2] * 0.08 : 0.0);
        double er = (n >= dR1 ? rawL[n - dR1] * 0.16 : 0.0) + (n >= dR2 ? rawR[n - dR2] * 0.08 : 0.0);
        double fade = (n > NSAMP - 1920) ? (double)(NSAMP - n) / 1920.0 : 1.0;
        L[n] = (rawL[n] + el) * fade;
        R[n] = (rawR[n] + er) * fade;
        if (fabs(L[n]) > peak) peak = fabs(L[n]);
        if (fabs(R[n]) > peak) peak = fabs(R[n]);
    }
    double gain = 1.55 / peak;
    double peak2 = 1e-9;
    for (int n = 0; n < NSAMP; n++) {
        L[n] = tanh(L[n] * gain);
        R[n] = tanh(R[n] * gain);
        if (fabs(L[n]) > peak2) peak2 = fabs(L[n]);
        if (fabs(R[n]) > peak2) peak2 = fabs(R[n]);
    }
    double norm = 0.94 / peak2;
    for (int n = 0; n < NSAMP; n++) { L[n] *= norm; R[n] *= norm; }

    write_wav_stereo(out_path, L, R, NSAMP);
    printf("Rendered 2D physical taiko don -> %s\n", out_path);
    free(rawL); free(rawR); free(L); free(R);
    return 0;
}
