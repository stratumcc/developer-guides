keytool -importcert -noprompt -alias orders-galera-ca -storetype PKCS12 \
  -file /etc/myapp/certs/orders-galera-ca.crt \
  -keystore /etc/myapp/certs/orders-galera-ca.p12 \
  -storepass "$TRUSTSTORE_PASSWORD"
