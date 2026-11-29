#!/usr/bin/env bash
set -euo pipefail

# Tham số 1 là tên DNS đầy đủ của máy Orthanc trên mạng Tailscale.
# Tham số 2 là thư mục chứa CA, chứng thư máy chủ và chứng thư công khai của hai máy khách.
# Tham số 3 và 4 lần lượt là IPv4 Tailscale của HospitalApi và máy vận hành.
[[ $# -eq 4 ]] || { echo "Usage: $0 <tailnet-dns-name> <tls-directory> <api-tailnet-ip> <importer-tailnet-ip>" >&2; exit 2; }
server_name=$1
tls_dir=$(realpath -e -- "$2")
api_ip=$3
importer_ip=$4
[[ "$server_name" =~ ^[a-z0-9-]+\.[a-z0-9-]+\.ts\.net$ && "$tls_dir" =~ ^/[a-zA-Z0-9_./-]+$ ]] ||
    { echo 'Invalid Tailscale DNS name or TLS directory.' >&2; exit 2; }

# $1 là địa chỉ cần đối chiếu với dải IPv4 Tailscale.
tail_ipv4() {
    [[ "$1" =~ ^100\.(6[4-9]|[7-9][0-9]|1[01][0-9]|12[0-7])\.(25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])\.(25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])$ ]]
}

# Lấy IP mạng riêng đang hoạt động, xác minh tên máy chủ và chuỗi chứng thư trước khi cấu hình.
ip=$(tailscale ip -4)
tail_ipv4 "$ip" && tail_ipv4 "$api_ip" && tail_ipv4 "$importer_ip" &&
    [[ "$ip" != "$api_ip" && "$ip" != "$importer_ip" && "$api_ip" != "$importer_ip" ]] ||
    { echo 'Expected three distinct Tailscale IPv4 addresses.' >&2; exit 2; }
openssl verify -CAfile "$tls_dir/ca.pem" -purpose sslserver -verify_hostname "$server_name" "$tls_dir/server.pem"
openssl verify -CAfile "$tls_dir/ca.pem" -purpose sslclient "$tls_dir/hospital-api.pem" "$tls_dir/importer.pem"

# Dùng serial do CA riêng cấp để chọn đúng một vai trò cho mỗi chứng thư mTLS hợp lệ.
api_serial=$(openssl x509 -in "$tls_dir/hospital-api.pem" -noout -serial)
importer_serial=$(openssl x509 -in "$tls_dir/importer.pem" -noout -serial)
api_serial=${api_serial#serial=}
importer_serial=${importer_serial#serial=}
[[ "$api_serial" =~ ^[0-9A-F]+$ && "$importer_serial" =~ ^[0-9A-F]+$ && "$api_serial" != "$importer_serial" ]]

# Trình duyệt và các máy ngang hàng không có chứng thư chỉ định không nhận được dữ liệu.
# Các biểu thức chỉ cho phép UID số và dùng URI nguyên bản để từ chối đường dẫn mã hóa.
proxy_config=$(mktemp)
trap 'rm -f -- "$proxy_config"' EXIT
cat > "$proxy_config" <<EOF
worker_processes 1;
pid /run/orthanc-private-proxy.pid;
# Chỉ giữ lỗi nghiêm trọng để hạn chế ghi URI vào nhật ký lỗi.
error_log stderr crit;

events {
    worker_connections 128;
}

http {
    # Không lưu đường dẫn có UID bệnh nhân hoặc nghiên cứu vào nhật ký truy cập.
    access_log off;
    client_max_body_size 9m;
    # Chừa đủ chỗ cho khóa gồm trạng thái TLS và số sê-ri chứng thư dài tới 20 byte.
    map_hash_bucket_size 128;

    # Ghép chứng thư đã xác thực với địa chỉ của đúng thiết bị nguồn.
    map "\$remote_addr:\$ssl_client_verify:\$ssl_client_serial" \$imaging_role {
        default unknown;
        "$api_ip:SUCCESS:$api_serial" hospital;
        "$importer_ip:SUCCESS:$importer_serial" importer;
    }

    map "\$imaging_role|\$request_method|\$request_uri" \$imaging_allowed {
        default 0;
        "~^hospital\\|GET\\|/dicom-web/studies/[0-9.]+/series/[0-9.]+/instances/[0-9.]+/frames/1/rendered\$" 1;
        "~^importer\\|POST\\|/dicom-web/studies\$" 1;
        "~^importer\\|GET\\|/dicom-web/studies\\?StudyInstanceUID=[0-9.]+\$" 1;
        "~^importer\\|GET\\|/dicom-web/studies/[0-9.]+/instances\$" 1;
        "~^importer\\|GET\\|/dicom-web/studies/[0-9.]+/series/[0-9.]+/instances/[0-9.]+\$" 1;
    }

    server {
        listen $ip:443 ssl;
        server_name $server_name;
        ssl_protocols TLSv1.2 TLSv1.3;
        ssl_certificate $tls_dir/server.pem;
        ssl_certificate_key $tls_dir/server.key;
        ssl_client_certificate $tls_dir/ca.pem;
        ssl_verify_client on;
        ssl_verify_depth 1;
        ssl_session_cache off;
        ssl_session_tickets off;

        location / {
            if (\$imaging_allowed = 0) { return 403; }

            # Chuyển luồng trực tiếp, không tạo tệp tạm chứa ảnh hoặc dữ liệu tải lên.
            proxy_http_version 1.1;
            proxy_request_buffering off;
            proxy_buffering off;
            proxy_set_header Host \$host;
            proxy_set_header Connection "";
            proxy_hide_header Cache-Control;
            add_header Cache-Control "no-store" always;
            proxy_pass http://127.0.0.1:8042;
        }
    }
}
EOF

# Kiểm tra cấu hình và chứng thư trước khi thay thế tệp đang chạy.
nginx -t -c "$proxy_config"
install -m 0644 "$proxy_config" /etc/nginx/orthanc-private.conf
cat > /etc/systemd/system/orthanc-private-proxy.service <<'EOF'
[Unit]
Description=Orthanc private DICOMweb mTLS proxy
After=network-online.target tailscaled.service orthanc.service
Wants=network-online.target
Requires=tailscaled.service orthanc.service
StartLimitIntervalSec=0

[Service]
Type=exec
ExecStart=/usr/sbin/nginx -c /etc/nginx/orthanc-private.conf -g "daemon off;"
ExecReload=/bin/kill -HUP $MAINPID
Restart=on-failure
RestartSec=5

[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl enable orthanc-private-proxy
systemctl restart orthanc-private-proxy
