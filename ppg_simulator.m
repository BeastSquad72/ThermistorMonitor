%% ppg_simulator.m
% Generates a simulated PPG (photoplethysmography) signal and exports it in the
% format the Thermistor Monitor app expects: time in ms + a value from 0 to 1.
%
% Outputs (written to the current folder):
%   ppg_data.csv     two columns: ms,ratio          (paste into Google Sheets, columns A and B)
%   ppg_packets.txt  lines like T,5120,0.50134      (same text format the app's data sources emit)

clear; clc; close all;

%% ---- 1. INPUTS: change these ------------------------------------------------
fs        = 50;     % sampling rate in Hz (samples per second)
duration  = 60;     % recording length in seconds
hrStart   = 70;     % heart rate at the start, in BPM
hrEnd     = 70;     % heart rate at the end (set higher than hrStart to simulate exercise)
baseline  = 0.50;   % steady (DC) level, 0 to 1
amplitude = 0.10;   % pulse size, peak to peak, 0 to 1 (a small fraction of the baseline)
noiseStd  = 0.005;  % random sensor noise (standard deviation)
breathHz  = 0.25;   % breathing rate in Hz (0.25 Hz = 15 breaths per minute)
driftAmp  = 0.02;   % size of the slow baseline wander caused by breathing
rng(1);             % fixed random seed so every run gives the same noise (remove for random)

%% ---- 2. TIME AXIS AND HEART RATE --------------------------------------------
n  = round(duration * fs);          % total number of samples
t  = (0:n-1)' / fs;                 % time of each sample, in seconds
hr = linspace(hrStart, hrEnd, n)';  % heart rate at each sample (BPM), ramps if start ~= end

% Phase = how far through the current heartbeat we are (0 to 1, then wraps to 0).
% Adding hr/60/fs each sample makes beats come faster as the heart rate rises.
phase = mod(cumsum(hr / 60 / fs), 1);

%% ---- 3. PULSE SHAPE ---------------------------------------------------------
% One beat = a tall systolic peak followed by a smaller, later diastolic bump
% (this gives the dip, or "dicrotic notch", between them on the downslope).
systolic  = exp(-((phase - 0.25) / 0.08).^2);
diastolic = 0.35 * exp(-((phase - 0.55) / 0.10).^2);
pulse = systolic + diastolic;
pulse = (pulse - min(pulse)) / (max(pulse) - min(pulse));  % rescale to 0..1
pulse = pulse - mean(pulse);                                % center it so the baseline stays put

%% ---- 4. BUILD THE SIGNAL ----------------------------------------------------
drift = driftAmp * sin(2 * pi * breathHz * t);   % slow wander from breathing
noise = noiseStd * randn(n, 1);                  % random sensor noise
ratio = baseline + amplitude * pulse + drift + noise;

% Keep values strictly inside 0 and 1. The app currently treats exactly 0 or 1
% as an open or short circuit (SENSOR FAULT), so real PPG values must avoid them.
ratio = min(max(ratio, 0.02), 0.98);

%% ---- 5. EXPORT --------------------------------------------------------------
ms = round(t * 1000);   % timestamps in milliseconds

fid = fopen('ppg_data.csv', 'wt');
fprintf(fid, '%d,%.5f\n', [ms ratio]');
fclose(fid);

fid = fopen('ppg_packets.txt', 'wt');
fprintf(fid, 'T,%d,%.5f\n', [ms ratio]');
fclose(fid);

%% ---- 6. PLOT AND SUMMARY ----------------------------------------------------
figure;
plot(t, ratio, 'LineWidth', 1);
xlim([0 min(10, duration)]);            % show the first 10 seconds so individual beats are visible
ylim([0 1]);
xlabel('Time (s)');
ylabel('Value (0 to 1)');
title(sprintf('Simulated PPG: %d to %d BPM, %d Hz', hrStart, hrEnd, fs));
grid on;

fprintf('Wrote %d samples (%.0f s at %d Hz).\n', n, duration, fs);
fprintf('Files: ppg_data.csv and ppg_packets.txt\n');
fprintf('Value range: %.3f to %.3f\n', min(ratio), max(ratio));
