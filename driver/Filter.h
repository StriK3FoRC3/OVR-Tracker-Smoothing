#pragma once
#include <openvr_driver.h>
#include <algorithm>
#include <array>
#include <cmath>

namespace smooth {
inline double Alpha(double dt, double ms) {
    return ms <= 0 ? 1.0 : -std::expm1(-dt / (ms / 1000.0));
}

inline vr::HmdQuaternion_t Normalize(vr::HmdQuaternion_t q) {
    double n = std::hypot(std::hypot(q.w, q.x), std::hypot(q.y, q.z));
    if (!std::isfinite(n) || n < 1e-12) return {1, 0, 0, 0};
    return {q.w / n, q.x / n, q.y / n, q.z / n};
}

inline vr::HmdQuaternion_t Slerp(vr::HmdQuaternion_t a, vr::HmdQuaternion_t b, double t) {
    a = Normalize(a);
    b = Normalize(b);
    double dot = a.w * b.w + a.x * b.x + a.y * b.y + a.z * b.z;
    if (dot < 0) {
        b = {-b.w, -b.x, -b.y, -b.z};
        dot = -dot;
    }
    dot = std::clamp(dot, 0.0, 1.0);
    double x = 1 - t, y = t;
    if (dot < .9995) {
        double angle = std::acos(dot), d = std::sin(angle);
        x = std::sin((1 - t) * angle) / d;
        y = std::sin(t * angle) / d;
    }
    return Normalize({x * a.w + y * b.w, x * a.x + y * b.x,
                      x * a.y + y * b.y, x * a.z + y * b.z});
}

inline std::array<double, 3> AngularVelocity(vr::HmdQuaternion_t from, vr::HmdQuaternion_t to, double dt) {
    auto a = Normalize(from), b = Normalize(to);
    vr::HmdQuaternion_t d = {
        b.w * a.w + b.x * a.x + b.y * a.y + b.z * a.z,
        -b.w * a.x + b.x * a.w - b.y * a.z + b.z * a.y,
        -b.w * a.y + b.x * a.z + b.y * a.w - b.z * a.x,
        -b.w * a.z - b.x * a.y + b.y * a.x + b.z * a.w
    };
    if (d.w < 0) d = {-d.w, -d.x, -d.y, -d.z};
    double n = std::hypot(d.x, d.y, d.z);
    double scale = n > 1e-12 ? 2 * std::atan2(n, d.w) / (n * dt) : 0;
    return {d.x * scale, d.y * scale, d.z * scale};
}

inline double AdaptiveTimeConstant(double ms, double dt, const std::array<double, 3>& sample,
                                   std::array<double, 3>& velocity, double referenceSpeed) {
    // Average directed motion before taking its magnitude so oscillating jitter cancels out.
    constexpr double velocityTimeMs = 30.0;
    constexpr double maxSpeedup = 8.0;
    double weight = Alpha(dt, velocityTimeMs);
    for (int i = 0; i < 3; ++i) {
        double value = std::isfinite(sample[i]) ? sample[i] : 0;
        velocity[i] = std::lerp(velocity[i], value, weight);
    }
    double speed = std::hypot(velocity[0], velocity[1], velocity[2]);
    return ms / std::min(maxSpeedup, 1.0 + speed / referenceSpeed);
}

// True when the pose reported a usable (finite, non-zero) velocity vector.
inline bool UsableVelocity(const double (&v)[3]) {
    return std::isfinite(v[0]) && std::isfinite(v[1]) && std::isfinite(v[2]) &&
           (v[0] != 0 || v[1] != 0 || v[2] != 0);
}

struct Filter {
    bool ready = false;
    double last = 0;
    vr::DriverPose_t previous{};
    std::array<double, 3> previousRawPosition{}, linearVelocity{}, angularVelocity{};
    vr::HmdQuaternion_t previousRawRotation{};

    void Reset() { ready = false; }

    void ResetAdaptiveMotion() {
        linearVelocity = {};
        angularVelocity = {};
    }

    void Apply(vr::DriverPose_t& p, double now, double posMs, double rotMs, bool adaptive = true, int sensitivity = 100) {
        if (!p.poseIsValid || !p.deviceIsConnected || p.result != vr::TrackingResult_Running_OK) {
            Reset();
            return;
        }
        for (double v : p.vecPosition) {
            if (!std::isfinite(v)) {
                Reset();
                return;
            }
        }
        auto rawRotation = p.qRotation;
        if (!std::isfinite(rawRotation.w) || !std::isfinite(rawRotation.x) ||
            !std::isfinite(rawRotation.y) || !std::isfinite(rawRotation.z) || !std::isfinite(now)) {
            Reset();
            return;
        }
        std::array<double, 3> rawPosition = {p.vecPosition[0], p.vecPosition[1], p.vecPosition[2]};
        double dt = now - last;
        if (!ready || dt <= 0 || dt > .25) {
            previous = p;
            if (!UsableVelocity(previous.vecVelocity))
                for (double& v : previous.vecVelocity) v = 0;
            if (!UsableVelocity(previous.vecAngularVelocity))
                for (double& v : previous.vecAngularVelocity) v = 0;
            previousRawPosition = rawPosition;
            previousRawRotation = rawRotation;
            ResetAdaptiveMotion();
            last = now;
            ready = true;
            return;
        }
        const double speedScale = 100.0 / sensitivity;
        // Reported velocities are read before output overwrites them; finite differences use a floored dt.
        constexpr double minDerivativeDt = 0.002;
        const double derivativeDt = std::max(dt, minDerivativeDt);
        const bool linearReported = UsableVelocity(p.vecVelocity);
        const bool angularReported = UsableVelocity(p.vecAngularVelocity);
        const std::array<double, 3> reportedLinear = {p.vecVelocity[0], p.vecVelocity[1], p.vecVelocity[2]};
        const std::array<double, 3> reportedAngular = {p.vecAngularVelocity[0], p.vecAngularVelocity[1], p.vecAngularVelocity[2]};
        if (posMs > 0) {
            if (adaptive) {
                constexpr double referenceMetersPerSecond = .25;
                std::array<double, 3> sample{};
                for (int i = 0; i < 3; ++i)
                    sample[i] = linearReported ? reportedLinear[i] : (rawPosition[i] - previousRawPosition[i]) / derivativeDt;
                posMs = AdaptiveTimeConstant(posMs, dt, sample, linearVelocity, referenceMetersPerSecond * speedScale);
            }
            double a = Alpha(dt, posMs);
            for (int i = 0; i < 3; ++i) {
                p.vecPosition[i] = std::lerp(previous.vecPosition[i], rawPosition[i], a);
                p.vecVelocity[i] = linearReported ? std::lerp(previous.vecVelocity[i], reportedLinear[i], a)
                                                  : (p.vecPosition[i] - previous.vecPosition[i]) / derivativeDt;
                p.vecAcceleration[i] = 0;
            }
        }
        if (rotMs > 0) {
            if (adaptive) {
                constexpr double referenceRadiansPerSecond = 2.0;
                auto sample = angularReported ? reportedAngular : AngularVelocity(previousRawRotation, rawRotation, derivativeDt);
                rotMs = AdaptiveTimeConstant(rotMs, dt, sample, angularVelocity, referenceRadiansPerSecond * speedScale);
            }
            const double rotAlpha = Alpha(dt, rotMs);
            p.qRotation = Slerp(previous.qRotation, rawRotation, rotAlpha);
            auto velocity = angularReported ? reportedAngular : AngularVelocity(previous.qRotation, p.qRotation, derivativeDt);
            for (int i = 0; i < 3; ++i) {
                p.vecAngularVelocity[i] = angularReported ? std::lerp(previous.vecAngularVelocity[i], velocity[i], rotAlpha) : velocity[i];
                p.vecAngularAcceleration[i] = 0;
            }
        }
        previous = p;
        previousRawPosition = rawPosition;
        previousRawRotation = rawRotation;
        last = now;
    }
};
}
