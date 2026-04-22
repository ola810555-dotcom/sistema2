CREATE DATABASE IF NOT EXISTS mensajeria_whatsapp
  CHARACTER SET utf8mb4
  COLLATE utf8mb4_unicode_ci;

USE mensajeria_whatsapp;

-- IP/host local para la base de datos:
-- 127.0.0.1
-- localhost
-- Puerto MySQL habitual:
-- 3306

CREATE TABLE IF NOT EXISTS usuarios (
    id BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    cuenta VARCHAR(30) NOT NULL UNIQUE,
    nombre VARCHAR(120) NOT NULL,
    usuario VARCHAR(80) NOT NULL UNIQUE,
    correo VARCHAR(150) NOT NULL UNIQUE,
    password_hash VARCHAR(255) NOT NULL,
    proveedor ENUM('local', 'facebook-demo', 'system') NOT NULL DEFAULT 'local',
    bio VARCHAR(255) NULL,
    foto_url VARCHAR(255) NULL,
    activo TINYINT(1) NOT NULL DEFAULT 1,
    creado_en TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    actualizado_en TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS conversaciones (
    id BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    tipo ENUM('directa', 'grupo') NOT NULL DEFAULT 'directa',
    titulo VARCHAR(150) NULL,
    creado_por BIGINT UNSIGNED NULL,
    ultima_actividad TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    creado_en TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    actualizado_en TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    INDEX idx_conversaciones_actividad (ultima_actividad),
    CONSTRAINT fk_conversaciones_creador
      FOREIGN KEY (creado_por) REFERENCES usuarios(id)
      ON DELETE SET NULL
      ON UPDATE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS conversacion_participantes (
    id BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    conversacion_id BIGINT UNSIGNED NOT NULL,
    usuario_id BIGINT UNSIGNED NOT NULL,
    rol ENUM('admin', 'miembro') NOT NULL DEFAULT 'miembro',
    archivado TINYINT(1) NOT NULL DEFAULT 0,
    silenciado TINYINT(1) NOT NULL DEFAULT 0,
    fijado TINYINT(1) NOT NULL DEFAULT 0,
    ultimo_leido_en DATETIME NULL,
    unido_en TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UNIQUE KEY uk_conversacion_usuario (conversacion_id, usuario_id),
    INDEX idx_participante_usuario (usuario_id),
    CONSTRAINT fk_participante_conversacion
      FOREIGN KEY (conversacion_id) REFERENCES conversaciones(id)
      ON DELETE CASCADE
      ON UPDATE CASCADE,
    CONSTRAINT fk_participante_usuario
      FOREIGN KEY (usuario_id) REFERENCES usuarios(id)
      ON DELETE CASCADE
      ON UPDATE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS mensajes (
    id BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    conversacion_id BIGINT UNSIGNED NOT NULL,
    remitente_id BIGINT UNSIGNED NOT NULL,
    reply_to_id BIGINT UNSIGNED NULL,
    tipo ENUM('texto', 'imagen', 'audio', 'archivo') NOT NULL DEFAULT 'texto',
    mensaje TEXT NOT NULL,
    editado TINYINT(1) NOT NULL DEFAULT 0,
    editado_en DATETIME NULL,
    eliminado TINYINT(1) NOT NULL DEFAULT 0,
    eliminado_en DATETIME NULL,
    estado ENUM('enviado', 'entregado', 'leido') NOT NULL DEFAULT 'enviado',
    creado_en TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    actualizado_en TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    INDEX idx_mensajes_conversacion (conversacion_id, creado_en),
    INDEX idx_mensajes_remitente (remitente_id),
    CONSTRAINT fk_mensaje_conversacion
      FOREIGN KEY (conversacion_id) REFERENCES conversaciones(id)
      ON DELETE CASCADE
      ON UPDATE CASCADE,
    CONSTRAINT fk_mensaje_remitente
      FOREIGN KEY (remitente_id) REFERENCES usuarios(id)
      ON DELETE CASCADE
      ON UPDATE CASCADE,
    CONSTRAINT fk_mensaje_reply
      FOREIGN KEY (reply_to_id) REFERENCES mensajes(id)
      ON DELETE SET NULL
      ON UPDATE CASCADE
) ENGINE=InnoDB;

-- Ejemplo basico de cuentas
INSERT INTO usuarios (cuenta, nombre, usuario, correo, password_hash, proveedor, bio)
VALUES
    ('pulse-bot', 'Pulse Bot', 'pulsebot', 'pulse@neontalk.local', 'sin-login', 'system', 'Bot de bienvenida'),
    ('luna-visual', 'Luna Visual', 'lunavisual', 'luna@neontalk.local', 'sin-login', 'system', 'Bot visual')
ON DUPLICATE KEY UPDATE
    nombre = VALUES(nombre),
    bio = VALUES(bio),
    actualizado_en = CURRENT_TIMESTAMP;

-- Ejemplo de conversacion directa
-- 1. Crear chat
-- INSERT INTO conversaciones (tipo, creado_por) VALUES ('directa', 1);
-- SET @chat_id = LAST_INSERT_ID();
--
-- 2. Agregar participantes
-- INSERT INTO conversacion_participantes (conversacion_id, usuario_id)
-- VALUES (@chat_id, 1), (@chat_id, 2);
--
-- 3. Crear mensaje
-- INSERT INTO mensajes (conversacion_id, remitente_id, mensaje)
-- VALUES (@chat_id, 1, 'Hola, este mensaje ya quedo guardado.');
--
-- 4. Editar mensaje
-- UPDATE mensajes
-- SET mensaje = 'Hola, este mensaje fue editado.',
--     editado = 1,
--     editado_en = NOW()
-- WHERE id = 1 AND remitente_id = 1;
--
-- 5. Borrar mensaje sin perder historial
-- UPDATE mensajes
-- SET mensaje = 'Mensaje eliminado',
--     eliminado = 1,
--     eliminado_en = NOW()
-- WHERE id = 1 AND remitente_id = 1;
--
-- 6. Refrescar la ultima actividad del chat
-- UPDATE conversaciones
-- SET ultima_actividad = NOW()
-- WHERE id = @chat_id;
