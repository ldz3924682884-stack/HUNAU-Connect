package cn.hunauhelper.local;

import android.content.Context;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.AtomicFile;

import java.io.DataInputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.CharBuffer;
import java.security.KeyStore;
import java.security.UnrecoverableKeyException;
import java.util.Arrays;
import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

/** Single-process storage. Call from a worker thread. */
final class Vault {
    private static final String PROVIDER = "AndroidKeyStore";
    private static final String ALIAS = "cn.hunauhelper.local.credentials.v1";
    private static final byte VERSION = 1;
    private static final int IV_BYTES = 12, TAG_BYTES = 16, HEADER = 1 + IV_BYTES;
    private static final int MAX_ACCOUNT = 512, MAX_PASSWORD = 4096;

    private Vault() {}

    private static AtomicFile file(Context c) {
        return new AtomicFile(new File(c.getNoBackupFilesDir(), "credentials.bin"));
    }

    private static KeyStore store() throws Exception {
        KeyStore ks = KeyStore.getInstance(PROVIDER);
        ks.load(null);
        return ks;
    }

    private static SecretKey key(boolean create) throws Exception {
        SecretKey key = (SecretKey) store().getKey(ALIAS, null);
        if (key != null) return key;
        if (!create) throw new UnrecoverableKeyException();
        KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, PROVIDER);
        generator.init(new KeyGenParameterSpec.Builder(ALIAS,
                KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                .setKeySize(256)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setRandomizedEncryptionRequired(true)
                .build());
        return generator.generateKey();
    }

    static synchronized boolean exists(Context c) {
        // openRead also recovers an interrupted update on older Android versions.
        try (FileInputStream ignored = file(c).openRead()) {
            return true;
        } catch (IOException absent) {
            return false;
        }
    }

    static synchronized void save(Context c, String account, String password) throws Exception {
        if (account == null || account.isEmpty() || account.length() > MAX_ACCOUNT
                || password == null || password.isEmpty() || password.length() > MAX_PASSWORD) {
            throw new IllegalArgumentException("Invalid credential length");
        }
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        cipher.init(Cipher.ENCRYPT_MODE, key(true));
        byte[] iv = cipher.getIV();
        if (iv == null || iv.length != IV_BYTES) throw new IOException("Unexpected IV length");
        cipher.updateAAD(new byte[] { VERSION });

        // Store the account length followed by both strings as UTF-16 code units.
        ByteBuffer plain = ByteBuffer.allocate(4 + 2 * (account.length() + password.length()));
        byte[] encrypted;
        try {
            plain.putInt(account.length()).asCharBuffer().put(account).put(password);
            encrypted = cipher.doFinal(plain.array());
        } finally {
            Arrays.fill(plain.array(), (byte) 0);
        }
        byte[] record = ByteBuffer.allocate(HEADER + encrypted.length)
                .put(VERSION).put(iv).put(encrypted).array();
        AtomicFile target = file(c);
        FileOutputStream out = target.startWrite();
        try {
            out.write(record);
            out.getFD().sync();
            target.finishWrite(out);
        } catch (Exception failure) {
            target.failWrite(out);
            throw failure;
        }
        // AtomicFile.finishWrite may report a failed rename only in the system log.
        if (!Arrays.equals(record, readRecord(target))) throw new IOException("Vault save failed");
    }

    private static byte[] readRecord(AtomicFile target) throws IOException {
        try (FileInputStream in = target.openRead()) {
            long size = in.getChannel().size();
            long charsBytes = size - HEADER - TAG_BYTES - 4;
            if (charsBytes < 4 || charsBytes > 2 * (MAX_ACCOUNT + MAX_PASSWORD)
                    || (charsBytes & 1) != 0) throw new IOException("Invalid vault size");
            byte[] record = new byte[(int) size];
            new DataInputStream(in).readFully(record);
            if (record[0] != VERSION) throw new IOException("Unknown vault format");
            return record;
        }
    }

    static synchronized String[] read(Context c) throws Exception {
        byte[] record = readRecord(file(c));
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        cipher.init(Cipher.DECRYPT_MODE, key(false),
                new GCMParameterSpec(TAG_BYTES * 8, record, 1, IV_BYTES));
        cipher.updateAAD(new byte[] { VERSION });
        byte[] plain = cipher.doFinal(record, HEADER, record.length - HEADER);
        try {
            ByteBuffer data = ByteBuffer.wrap(plain);
            int split = data.getInt();
            CharBuffer chars = data.asCharBuffer();
            if (split < 1 || split > MAX_ACCOUNT || split >= chars.length()
                    || chars.length() - split > MAX_PASSWORD) throw new IOException("Invalid vault data");
            return new String[] { chars.subSequence(0, split).toString(),
                    chars.subSequence(split, chars.length()).toString() };
        } finally {
            Arrays.fill(plain, (byte) 0);
        }
    }

    static synchronized void clear(Context c) throws Exception {
        AtomicFile target = file(c);
        try {
            store().deleteEntry(ALIAS);
        } finally {
            target.delete();
        }
        if (exists(c)) throw new IOException("Vault deletion failed");
    }
}
