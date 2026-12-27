package com.example.phonemic;

import android.Manifest;
import android.app.Activity;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.media.*;
import android.os.Bundle;
import android.view.Gravity;
import android.view.WindowManager;
import android.widget.*;
import java.net.*;

public class MainActivity extends Activity {
    private volatile Thread worker;
    private EditText ip;
    private Button button;
    private TextView status;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setGravity(Gravity.CENTER);
        box.setPadding(60, 60, 60, 60);
        ip = new EditText(this);
        ip.setHint("IP компьютера, например 192.168.1.10");
        ip.setSingleLine();
        final SharedPreferences prefs = getPreferences(MODE_PRIVATE);
        ip.setText(prefs.getString("ip", ""));
        button = new Button(this);
        button.setText("Включить микрофон");
        status = new TextView(this);
        status.setGravity(Gravity.CENTER);
        box.addView(ip);
        box.addView(button);
        box.addView(status);
        setContentView(box);
        button.setOnClickListener(v -> {
            if (worker != null) { stop(); return; }
            if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
                requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, 1);
                return;
            }
            String host = ip.getText().toString().trim();
            if (host.isEmpty()) { status.setText("Введите IP из окна программы на ПК"); return; }
            prefs.edit().putString("ip", host).apply();
            start(host);
        });
    }

    private void start(final String host) {
        worker = new Thread(() -> {
            AudioRecord rec = null;
            try (DatagramSocket socket = new DatagramSocket()) {
                InetAddress address = InetAddress.getByName(host);
                int min = AudioRecord.getMinBufferSize(48000, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
                rec = new AudioRecord(MediaRecorder.AudioSource.VOICE_COMMUNICATION, 48000,
                        AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT, Math.max(min, 3840));
                rec.startRecording();
                byte[] data = new byte[960]; // 10 мс
                while (worker == Thread.currentThread()) {
                    int n = rec.read(data, 0, data.length);
                    if (n < 0) throw new Exception("микрофон недоступен");
                    if (n == data.length) socket.send(new DatagramPacket(data, n, address, 50005));
                }
            } catch (Exception e) {
                final Thread me = Thread.currentThread();
                runOnUiThread(() -> { if (worker == me) { stop(); status.setText("Ошибка: " + e.getMessage()); } });
            } finally {
                if (rec != null) rec.release();
            }
        });
        worker.start();
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        button.setText("Выключить микрофон");
        status.setText("Звук отправляется. Не сворачивайте приложение.");
    }

    private void stop() {
        worker = null;
        getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        button.setText("Включить микрофон");
        status.setText("");
    }

    @Override protected void onStop() {
        super.onStop();
        if (worker != null) stop();
    }
}
